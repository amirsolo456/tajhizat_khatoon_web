using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

// Separate Identity-only OTP purpose and persistence. Customer accounts and challenges are never queried here.
public sealed class AdminSmsAuth(KhatoonDbContext db, UserManager<AdminUser> users,
    ICustomerOtpSender sender, IConfiguration config, IWebHostEnvironment environment)
{
    internal const string Provider = "Khatoon.AdminSms.v1";
    internal const string Claim = "khatoon_admin_sms";
    private const string Enrollment = "Manager";
    private const string Challenge = "Challenge";
    private const string OwnerVerified = "OwnerVerified";
    public bool Configured => config.GetValue<bool>("AdminSms:Enabled");
    public long OwnerId => long.TryParse(config["AdminSms:OwnerUserId"], out var id) && id > 0 ? id : 0;
    private string? OwnerPhone => CustomerPhone.Normalize(config["AdminSms:OwnerMobile"]);
    // Recovery is controlled exclusively by protected server configuration, never
    // reopened because a database marker was deleted or altered.
    public Task<bool> EmergencyAllowedAsync(CancellationToken ct)
        => Task.FromResult(Configured&&OwnerId>0&&config.GetValue<bool>("AdminSms:AllowEmergencyPassword"));
    private byte[]? Secret()
    {
        try { var key=Convert.FromBase64String(config["AdminSms:OtpSecret"]??"");
            return key.Length==32 && key.Any(b=>b!=0) ? key : null; }
        catch(FormatException){return null;}
    }
    public bool Enabled => Configured && OwnerId>0 && OwnerPhone is not null && Secret() is not null && sender.Enabled;
    private DbSet<IdentityUserToken<long>> Tokens => db.Set<IdentityUserToken<long>>();
    private Task LockAsync(CancellationToken ct) => db.Database.ExecuteSqlRawAsync(
        "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource='KhatoonAdminSmsV1',@LockOwner='Transaction',@LockMode='Exclusive',@LockTimeout=5000; IF @r<0 THROW 51001,'Admin OTP lock unavailable',1;",ct);
    private Task<IdentityUserToken<long>?> TokenAsync(long id,string name,CancellationToken ct)
        => Tokens.SingleOrDefaultAsync(x=>x.UserId==id&&x.LoginProvider==Provider&&x.Name==name,ct);
    private async Task SetAsync(long id,string name,string value,CancellationToken ct)
    {
        var existing=await TokenAsync(id,name,ct);
        if(existing is null)Tokens.Add(new(){UserId=id,LoginProvider=Provider,Name=name,Value=value});
        else existing.Value=value;
    }
    private static string Digest(byte[] key,string input)=>Convert.ToHexString(HMACSHA256.HashData(key,Encoding.UTF8.GetBytes(input)));
    private static bool Equal(string a,string b)=>CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a),Encoding.ASCII.GetBytes(b));
    private string Binding(AdminUser user,string phone)=>Digest(Secret()!, $"admin-session|{user.Id}|{phone}|{user.SecurityStamp}");
    private string EnrollmentBinding(AdminUser user,string state)
        => state+":"+Digest(Secret()!,$"admin-enrollment|{user.Id}|{user.PhoneNumber}|{user.SecurityStamp}|{state}");
    private bool EnrollmentValid(AdminUser user,string? value,string state)
        => Secret() is not null&&CustomerPhone.Normalize(user.PhoneNumber)==user.PhoneNumber&&user.PhoneNumber is not null
           &&value is not null&&Equal(value,EnrollmentBinding(user,state));

    private sealed record State(Guid Id,string? Hash,DateTime Expires,DateTime LastSent,DateTime Window,int Count,int Failures);
    private static State? Parse(string? json)
    {
        try{return json is null?null:JsonSerializer.Deserialize<State>(json);}
        catch(JsonException){return null;}
    }
    private async Task<AdminUser?> FindAsync(string phone,CancellationToken ct)
    {
        AdminUser? user;
        if(phone==OwnerPhone) user=await db.Users.SingleOrDefaultAsync(x=>x.Id==OwnerId,ct);
        else
        {
            var matches=await (from u in db.Users join t in Tokens on u.Id equals t.UserId
                where u.Id!=OwnerId && u.PhoneNumber==phone && t.LoginProvider==Provider && t.Name==Enrollment
                select new { User=u, t.Value }).Take(2).ToListAsync(ct);
            user=matches.Count==1&&EnrollmentValid(matches[0].User,matches[0].Value,"active")?matches[0].User:null;
        }
        return user is not null && await users.IsInRoleAsync(user,"Administrator") ? user : null;
    }
    public async Task<Guid> RequestAsync(string phone,CancellationToken ct)
    {
        // Always return an indistinguishable challenge for well-formed requests.
        var id=Guid.NewGuid();var key=Secret();
        if(!Enabled||key is null)return id;
        var started=System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var code=RandomNumberGenerator.GetInt32(1_000_000).ToString("D6",System.Globalization.CultureInfo.InvariantCulture);
            AdminUser? user;
            await using(var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct))
            {
                await LockAsync(ct);
                user=await FindAsync(phone,ct);
                if(user is null)return id;
                var token=await TokenAsync(user.Id,Challenge,ct);
                var state=Parse(token?.Value);var now=DateTime.UtcNow;
                if(state is not null && (state.LastSent>now.AddSeconds(-60)||(state.Window>now.AddHours(-1)&&state.Count>=5)))return id;
                var window=state is not null && state.Window>now.AddHours(-1)?state.Window:now;
                var count=window==now?1:(state!.Count+1);
                await SetAsync(user.Id,Challenge,JsonSerializer.Serialize(new State(id,Digest(key,$"admin-otp|{user.Id}|{phone}|{id:N}|{code}"),now.AddMinutes(5),now,window,count,0)),ct);
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            }
            if(!await sender.SendAsync(phone,code,ct))
            {
                // Invalidate only this challenge, preserving its rate limits, even if request canceled.
                using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var token=await TokenAsync(user.Id,Challenge,cleanup.Token);
                // The tracked value may be stale. Use exact compare-and-swap, never delete a newer request.
                var old=token?.Value;var state=Parse(old);
                if(state is not null&&state.Id==id)
                {
                    var invalidated=JsonSerializer.Serialize(state with{Hash=null});
                    await Tokens.Where(x=>x.UserId==user.Id&&x.LoginProvider==Provider&&x.Name==Challenge&&x.Value==old)
                        .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Value,invalidated),cleanup.Token);
                }
                // Decoy challenge is not usable even if cleanup failed.
                return Guid.NewGuid();
            }
            return id;
        }
        catch(DbUpdateException){return Guid.NewGuid();}
        catch(SqlException){return Guid.NewGuid();}
        catch(OperationCanceledException){return Guid.NewGuid();}
        finally
        {
            // Provider's bounded request is 8s. Match a common minimum response time for valid and unknown numbers.
            if(environment.IsProduction()&&!ct.IsCancellationRequested)
            {
                var remain=TimeSpan.FromSeconds(9)-started.Elapsed;
                if(remain>TimeSpan.Zero)try{await Task.Delay(remain,ct);}catch(OperationCanceledException){}
            }
        }
    }

    public async Task<(AdminUser User,string Binding)?> VerifyAsync(string phone,Guid id,string input,CancellationToken ct)
    {
        var key=Secret();var code=CustomerPhone.Digits(input);
        if(!Enabled||key is null||CustomerPhone.Normalize(phone)!=phone||!CustomerPhone.ValidCode(code))return null;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);await LockAsync(ct);
            var user=await FindAsync(phone,ct);
            if(user is null)return null;
            var token=await TokenAsync(user.Id,Challenge,ct);var state=Parse(token?.Value);
            if(state is null||state.Id!=id||state.Hash is null||state.Expires<=DateTime.UtcNow||state.Failures>=5)return null;
            if(!Equal(state.Hash,Digest(key,$"admin-otp|{user.Id}|{phone}|{id:N}|{code}")))
            {
                var failures=state.Failures+1;token!.Value=JsonSerializer.Serialize(state with{Failures=failures,Hash=failures>=5?null:state.Hash});
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return null;
            }
            token!.Value=JsonSerializer.Serialize(state with{Hash=null});
            user.LastLoginUtc=DateTime.UtcNow;
            if(user.Id!=OwnerId)user.PhoneNumberConfirmed=true;
            if(user.Id==OwnerId)await SetAsync(user.Id,OwnerVerified,Digest(key,$"owner-verified|{user.Id}|{phone}"),ct);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return(user,Binding(user,phone));
        }
        catch(DbUpdateException){return null;}
        catch(SqlException){return null;}
    }
    // Called at every admin-cookie authentication, not merely Identity's periodic security-stamp interval.
    public async Task<bool> IsSessionAllowedAsync(ClaimsPrincipal? principal,CancellationToken ct)
    {
        var id=principal is null?null:users.GetUserId(principal);var binding=principal?.FindFirstValue(Claim);
        if(!long.TryParse(id,out var userId))return false;
        if(!Configured&&binding is null)return true;
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==userId,ct);
        if(user is null||!await users.IsInRoleAsync(user,"Administrator"))return false;
        if(binding is null)return userId==OwnerId&&await EmergencyAllowedAsync(ct);
        if(!Enabled)return false;
        var phone=userId==OwnerId?OwnerPhone:user.PhoneNumber;
        return phone is not null && await FindAsync(phone,ct) is { } current && current.Id==userId && Equal(binding,Binding(current,phone));
    }
    public async Task<bool> IsOwnerAsync(ClaimsPrincipal principal,CancellationToken ct)
        => principal.HasClaim(x=>x.Type==Claim) && users.GetUserId(principal)==OwnerId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        && await IsSessionAllowedAsync(principal,ct);
    public async Task<bool> IsOwnerVerifiedAsync(CancellationToken ct)
    {
        if(!Configured||OwnerId<=0||OwnerPhone is not string phone||Secret() is not byte[] key)return false;
        var marker=await Tokens.AsNoTracking().SingleOrDefaultAsync(x=>x.UserId==OwnerId&&x.LoginProvider==Provider&&x.Name==OwnerVerified,ct);
        return marker?.Value is string value&&Equal(value,Digest(key,$"owner-verified|{OwnerId}|{phone}"));
    }
    public sealed record Manager(long Id,string MaskedPhone,bool Active);
    public async Task<IReadOnlyList<Manager>> ListAsync(CancellationToken ct)
    {
        var list=await (from u in db.Users join t in Tokens on u.Id equals t.UserId
            where t.LoginProvider==Provider&&t.Name==Enrollment&&u.Id!=OwnerId
            select new {User=u,t.Value}).AsNoTracking().ToListAsync(ct);
        return list.Where(x=>EnrollmentValid(x.User,x.Value,"active")||EnrollmentValid(x.User,x.Value,"disabled"))
            .Select(x=>new Manager(x.User.Id,x.User.PhoneNumber is {Length:13} p ? "09••••••"+p[^3..]:"••••",EnrollmentValid(x.User,x.Value,"active"))).ToList();
    }
    public async Task<bool> AddAsync(ClaimsPrincipal principal,string input,CancellationToken ct)
    {
        var phone=CustomerPhone.Normalize(input);
        if(phone is null||phone==OwnerPhone)return false;
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);await LockAsync(ct);
        if(!await IsOwnerAsync(principal,ct))return false;
        // Never attach a phone to an existing unrelated Identity account.
        if(await db.Users.AnyAsync(x=>x.PhoneNumber==phone,ct))return false;
        var name="manager-"+Guid.NewGuid().ToString("N")+"@identity.invalid";
        var user=new AdminUser{UserName=name,Email=name,PhoneNumber=phone,EmailConfirmed=false,PhoneNumberConfirmed=false};
        if(!(await users.CreateAsync(user)).Succeeded||!(await users.AddToRoleAsync(user,"Administrator")).Succeeded)return false;
        await SetAsync(user.Id,Enrollment,EnrollmentBinding(user,"active"),ct);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
    public async Task<bool> DisableAsync(ClaimsPrincipal principal,long id,CancellationToken ct)
    {
        if(id<=0||id==OwnerId)return false; // configured owner cannot be removed from web UI
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);await LockAsync(ct);
        if(!await IsOwnerAsync(principal,ct))return false;
        var token=await TokenAsync(id,Enrollment,ct);
        if(token is null)return false;
        var user=await db.Users.SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(user is null||!EnrollmentValid(user,token.Value,"active")||!(await users.RemoveFromRoleAsync(user,"Administrator")).Succeeded||!(await users.UpdateSecurityStampAsync(user)).Succeeded)return false;
        token.Value=EnrollmentBinding(user,"disabled");
        var challenge=await TokenAsync(id,Challenge,ct);
        if(challenge is not null)Tokens.Remove(challenge);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
}
