using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public static partial class CustomerPhone
{
    [GeneratedRegex(@"\A9[0-9]{9}\z",RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
    [GeneratedRegex(@"\A[0-9]{6}\z",RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
    public static string Digits(string? value)=>new((value??"").Trim().Select(c=>c is >= '۰' and <= '۹'?(char)('0'+c-'۰'):c is >= '٠' and <= '٩'?(char)('0'+c-'٠'):c).ToArray());
    public static string? Normalize(string? value)
    {
        var phone=Digits(value);
        if(phone.StartsWith("+98",StringComparison.Ordinal))phone=phone[3..];
        else if(phone.StartsWith("0098",StringComparison.Ordinal))phone=phone[4..];
        else if(phone.StartsWith("0",StringComparison.Ordinal))phone=phone[1..];
        return NumberPattern().IsMatch(phone)?"+98"+phone:null;
    }
    public static bool ValidCode(string value)=>CodePattern().IsMatch(value);
}

public interface ICustomerOtpSender
{
    bool Enabled {get;}
    Task<bool> SendAsync(string phone,string code,CancellationToken ct);
}

// Explicit opt-in local testing only. No fixed OTP, no web response or logging of code.
public sealed class DevelopmentCustomerOtpSender(IConfiguration config,IWebHostEnvironment environment) : ICustomerOtpSender
{
    private readonly SemaphoreSlim gate=new(1,1);
    public bool Enabled=>environment.IsDevelopment()&&config["CustomerAuth:Provider"]=="Development";
    public async Task<bool> SendAsync(string phone,string code,CancellationToken ct)
    {
        if(!Enabled)return false;
        var path=config["CustomerAuth:DevelopmentOtpFile"]??Path.Combine(Path.GetTempPath(),"KhatoonCustomerOtp.log");
        if(!Path.IsPathFullyQualified(path))return false;
        path=Path.GetFullPath(path);
        var relative=Path.GetRelativePath(Path.GetTempPath(),path);
        if(relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||Path.IsPathRooted(relative))return false;
        await gate.WaitAsync(ct);
        try
        {
            if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
            await File.AppendAllTextAsync(path,phone+" "+code+Environment.NewLine,ct);
            return true;
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
        finally{gate.Release();}
    }
}

public sealed record OtpRequestResult(Guid? ChallengeId,string? Phone,string Message);
public sealed class CustomerPhoneAuth(KhatoonDbContext db,ICustomerOtpSender sender,IConfiguration config)
{
    public const string Scheme="Khatoon.Customer";
    public const string CustomerClaim="khatoon_customer_id";
    private byte[]? Secret()
    {
        try{var key=Convert.FromBase64String(config["CustomerAuth:OtpSecret"]??"");return key.Length>=32?key:null;}
        catch(FormatException){return null;}
    }
    public bool Enabled=>sender.Enabled&&Secret() is not null;
    private static string Hash(byte[] key,string phone,Guid id,string code)=>Convert.ToHexString(HMACSHA256.HashData(key,Encoding.UTF8.GetBytes($"{phone}|{id:N}|{code}")));
    private Task LockAsync(string phone,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={("KhatoonCustomerOtp:"+phone)}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=5000;
        IF @result < 0 THROW 51001, 'Customer OTP lock unavailable', 1;",ct);

    public async Task<OtpRequestResult> RequestAsync(string? input,CancellationToken ct)
    {
        var phone=CustomerPhone.Normalize(input);var key=Secret();
        if(phone is null)return new(null,null,"شماره موبایل ایران معتبر نیست.");
        if(!sender.Enabled||key is null)return new(null,null,"ارسال کد تأیید هنوز فعال نشده است.");
        var now=DateTime.UtcNow;var id=Guid.NewGuid();var code=RandomNumberGenerator.GetInt32(0,1_000_000).ToString("D6",System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            await using(var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct))
            {
                await LockAsync(phone,ct);
                var state=await db.CustomerOtps.SingleOrDefaultAsync(x=>x.Phone==phone,ct);
                if(state is null){state=new CustomerOtp{Phone=phone,WindowStartUtc=now};db.CustomerOtps.Add(state);}
                if(state.LastSentUtc>now.AddSeconds(-60))return new(null,null,"برای درخواست دوباره کد ۶۰ ثانیه صبر کنید.");
                if(state.WindowStartUtc<=now.AddHours(-1)){state.WindowStartUtc=now;state.SendCount=0;}
                if(state.SendCount>=5)return new(null,null,"تعداد درخواست کد بیش از حد مجاز است؛ بعداً تلاش کنید.");
                state.ChallengeId=id;state.CodeHash=Hash(key,phone,id,code);state.ExpiresUtc=now.AddMinutes(5);state.LastSentUtc=now;state.SendCount++;state.FailedAttempts=0;
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            }
            if(!await sender.SendAsync(phone,code,ct))
            {
                // The provider may fail because the browser disconnected. Invalidate this
                // exact challenge with a separate bounded token even if the request was canceled.
                // Keep the existing per-phone cooldown and hourly limits for failed/ambiguous sends.
                using var invalidate=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await db.CustomerOtps.Where(x=>x.Phone==phone&&x.ChallengeId==id).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.CodeHash,(string?)null),invalidate.Token);
                }
                catch(OperationCanceledException){/* No challenge is returned even if cleanup times out. */}
                return new(null,null,"ارسال کد تأیید انجام نشد؛ بعداً تلاش کنید.");
            }
            return new(id,phone,"کد تأیید صادر شد.");
        }
        catch(DbUpdateException){return new(null,null,"درخواست انجام نشد؛ دوباره تلاش کنید.");}
        catch(SqlException){return new(null,null,"درخواست انجام نشد؛ دوباره تلاش کنید.");}
    }

    public async Task<Customer?> VerifyAsync(string phone,Guid id,string? input,CancellationToken ct)
    {
        var code=CustomerPhone.Digits(input);var key=Secret();
        if(key is null||!sender.Enabled||CustomerPhone.Normalize(phone)!=phone||!CustomerPhone.ValidCode(code))return null;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await LockAsync(phone,ct);
            var state=await db.CustomerOtps.SingleOrDefaultAsync(x=>x.Phone==phone,ct);
            if(state is null||state.ChallengeId!=id||state.CodeHash is null||state.ExpiresUtc<=DateTime.UtcNow||state.FailedAttempts>=5)return null;
            var expected=Hash(key,phone,id,code);
            if(!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected),Encoding.ASCII.GetBytes(state.CodeHash)))
            {
                state.FailedAttempts++;if(state.FailedAttempts>=5)state.CodeHash=null;
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return null;
            }
            state.CodeHash=null;
            var customer=await db.Customers.SingleOrDefaultAsync(x=>x.Phone==phone,ct);
            if(customer is null){customer=new Customer{Phone=phone};db.Customers.Add(customer);}
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return customer.IsActive?customer:null;
        }
        catch(DbUpdateException){return null;}
        catch(SqlException){return null;}
    }
}
