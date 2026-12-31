using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class DeliveryMethodInput
{
    public long Id {get;set;}
    public string? Revision {get;set;}
    public string? Name {get;set;}
    public DeliveryMethodKind? Kind {get;set;}
    public string? FeeToman {get;set;}
    public bool ZeroFeeConfirmed {get;set;}
    public bool Nationwide {get;set;}
    public bool IsEnabled {get;set;}
    public int SortOrder {get;set;}
    public string? Instructions {get;set;}
    public string? CoverageText {get;set;}
}
public sealed record DeliveryArea(string ProvinceKey,string CityKey,string ProvinceName,string? CityName);
public sealed record DeliveryMethodView(long Id,string Name,DeliveryMethodKind Kind,long? FeeIrr,bool ZeroFeeConfirmed,
    bool Nationwide,bool IsEnabled,int SortOrder,string? Instructions,string Revision,IReadOnlyList<DeliveryArea> Coverage);
public enum DeliverySaveOutcome { Saved, Invalid, Conflict, NotFound, Forbidden }
public sealed record DeliverySaveResult(DeliverySaveOutcome Outcome,string Message);

public static class DeliveryRules
{
    public const int MaximumMethods=100;
    public const int MaximumAreas=64;
    public const int MaximumCoverageText=14000;
    private static readonly HashSet<string> Unknown=new(StringComparer.Ordinal)
        {"نامشخص","نامعلوم","سایر","ناموجود","unknown","other","none","unspecified"};
    public static string KindLabel(DeliveryMethodKind kind)=>kind switch
    {
        DeliveryMethodKind.FixedFee=>"هزینه ثابت",
        DeliveryMethodKind.Pickup=>"تحویل حضوری",
        DeliveryMethodKind.ManualQuote=>"استعلام هزینه حمل",
        _=>"نامعتبر"
    };
    public static string? CleanText(string? raw,int max)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Length>max*2)return null;
        string value;
        try{value=raw.Trim().Normalize(NormalizationForm.FormKC);}
        catch(ArgumentException){return null;}
        if(value.Length==0||value.Length>max)return null;
        foreach(var rune in value.EnumerateRunes())
        {
            var category=Rune.GetUnicodeCategory(rune);
            if(category==UnicodeCategory.Control||category==UnicodeCategory.Format&&rune.Value!=0x200C)return null;
        }
        return value;
    }
    public static (string Name,string Key)? DestinationPart(string? raw)
    {
        var name=CleanText(raw,100);
        if(name is null)return null;
        var normalized=CustomerPhone.Digits(name.Replace('ي','ی').Replace('ى','ی').Replace('ك','ک')).ToLowerInvariant();
        var key=new StringBuilder(normalized.Length);
        var letters=0;
        foreach(var rune in normalized.EnumerateRunes())
        {
            if(Rune.IsLetter(rune)){letters++;key.Append(rune.ToString());}
            else if(Rune.IsDigit(rune)||Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)
                key.Append(rune.ToString());
            else if(rune.Value is ' ' or '-' or 0x200C or 0x2010 or 0x2011)continue;
            else return null;
        }
        var result=key.ToString();
        if(letters<2||result.Length>100||Unknown.Contains(result))return null;
        return (name,result);
    }
    public static bool TryToman(string? raw,out long irr)
    {
        irr=0;var value=CustomerPhone.Digits(raw);
        if(value.Length==0||value.Length>18||value.Any(c=>c<'0'||c>'9')||
            !long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var toman)||toman>CatalogRules.MaxToman)return false;
        irr=CatalogRules.TomanToIrr(toman);return true;
    }
    public static bool ValidFee(DeliveryMethodKind kind,long? fee,bool zero)=>kind switch
    {
        DeliveryMethodKind.FixedFee=>fee is long n&&n>=0&&(n==0)==zero,
        DeliveryMethodKind.Pickup=>fee==0&&zero,
        DeliveryMethodKind.ManualQuote=>fee is null&&!zero,
        _=>false
    };
    public static IReadOnlyList<DeliveryArea>? ParseCoverage(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw))return [];
        if(raw.Length>MaximumCoverageText)return null;
        var result=new List<DeliveryArea>();
        var keys=new HashSet<(string,string)>();
        foreach(var line in raw.Replace("\r\n","\n").Replace('\r','\n').Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var parts=line.Split('|',StringSplitOptions.TrimEntries);
            if(parts.Length is <1 or >2||DestinationPart(parts[0]) is not {} province)return null;
            (string Name,string Key)? city=null;
            if(parts.Length==2)
            {
                // A trailing separator is an incomplete city, not consent to
                // silently broaden the coverage to the entire province.
                city=DestinationPart(parts[1]);if(city is null)return null;
            }
            if(!keys.Add((province.Key,city?.Key??""))||result.Count>=MaximumAreas)return null;
            result.Add(new(province.Key,city?.Key??"",province.Name,city?.Name));
        }
        // A whole-province entry already covers its cities. Reject overlapping
        // redundant entries instead of storing an ambiguous configuration.
        if(result.GroupBy(x=>x.ProvinceKey).Any(g=>g.Count()>1&&g.Any(x=>x.CityKey=="")))return null;
        return result;
    }
    internal static bool Covers(DeliveryMethod row,string province,string city)
    {
        // Fail closed on incomplete or contradictory persisted scope settings.
        if(row.Nationwide)return row.Coverage.Count==0;
        return row.Coverage.Count>0&&row.Coverage.Any(x=>x.ProvinceKey==province&&(x.CityKey==""||x.CityKey==city));
    }
}

public sealed class DeliveryMethodService(KhatoonDbContext db)
{
    internal const string LockKey="KhatoonDelivery:settings";
    // Future checkout must take this lock in the existing reservation transaction
    // before resolving a selected quote; settings writes use exactly the same lock.
    internal Task LockAsync(CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={LockKey}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=10000;
        IF @result < 0 THROW 51008, 'Delivery configuration lock unavailable', 1;",ct);
    private static DeliveryMethodView Map(DeliveryMethod row)=>new(row.Id,row.Name,row.Kind,row.FeeIrr,row.ZeroFeeConfirmed,
        row.Nationwide,row.IsEnabled,row.SortOrder,row.Instructions,Convert.ToBase64String(row.RowVersion),
        row.Coverage.OrderBy(x=>x.ProvinceKey).ThenBy(x=>x.CityKey).Select(x=>new DeliveryArea(x.ProvinceKey,x.CityKey,x.ProvinceName,x.CityName)).ToArray());
    public async Task<IReadOnlyList<DeliveryMethodView>> ListAsync(CancellationToken ct)
    {
        var rows=await db.DeliveryMethods.AsNoTracking().Include(x=>x.Coverage)
            .OrderBy(x=>x.SortOrder).ThenBy(x=>x.Id).Take(DeliveryRules.MaximumMethods).ToListAsync(ct);
        return rows.Select(Map).ToArray();
    }
    public async Task<DeliveryMethodView?> ReadAsync(long id,CancellationToken ct)
    {
        var row=await db.DeliveryMethods.AsNoTracking().Include(x=>x.Coverage).SingleOrDefaultAsync(x=>x.Id==id,ct);
        return row is null?null:Map(row);
    }
    public static DeliveryMethodInput Input(DeliveryMethodView row)=>new()
    {
        Id=row.Id,Revision=row.Revision,Name=row.Name,Kind=row.Kind,FeeToman=row.FeeIrr.HasValue?(row.FeeIrr.Value/10m).ToString(CultureInfo.InvariantCulture):null,
        ZeroFeeConfirmed=row.ZeroFeeConfirmed,Nationwide=row.Nationwide,IsEnabled=row.IsEnabled,SortOrder=row.SortOrder,Instructions=row.Instructions,
        CoverageText=string.Join("\n",row.Coverage.Select(x=>x.CityName is null?x.ProvinceName:x.ProvinceName+" | "+x.CityName))
    };
    private static bool Matches(DeliveryMethod row,string? revision)
    {
        if(revision is null||revision.Length!=12)return false;
        Span<byte> bytes=stackalloc byte[8];
        return Convert.TryFromBase64String(revision,bytes,out var count)&&count==8&&bytes.SequenceEqual(row.RowVersion);
    }
    public async Task<DeliverySaveResult> SaveAsync(DeliveryMethodInput input,long adminId,CancellationToken ct)
    {
        if(adminId<=0)return new(DeliverySaveOutcome.Forbidden,"دسترسی محدود است.");
        if(input.Id<0)return new(DeliverySaveOutcome.Invalid,"شناسه روش ارسال نامعتبر است.");
        var name=DeliveryRules.CleanText(input.Name,100);
        var instructions=DeliveryRules.CleanText(input.Instructions,300);
        var coverage=DeliveryRules.ParseCoverage(input.CoverageText);
        if(name is null||name.Length<2||input.Kind is not {} kind||input.SortOrder is <0 or >10000||
            !string.IsNullOrWhiteSpace(input.Instructions)&&instructions is null||coverage is null)
            return new(DeliverySaveOutcome.Invalid,"نام، نوع، توضیحات، ترتیب و محدوده‌ها را بررسی کنید.");
        long? fee=null;
        if(kind==DeliveryMethodKind.ManualQuote)
        {
            if(!string.IsNullOrWhiteSpace(input.FeeToman)||input.ZeroFeeConfirmed)
                return new(DeliverySaveOutcome.Invalid,"روش استعلام هزینه مبلغ یا تأیید رایگان ندارد.");
        }
        else
        {
            if(!DeliveryRules.TryToman(input.FeeToman,out var irr))
                return new(DeliverySaveOutcome.Invalid,"هزینه را به تومان صحیح و بدون جداکننده وارد کنید.");
            fee=irr;
        }
        if(!DeliveryRules.ValidFee(kind,fee,input.ZeroFeeConfirmed))
            return new(DeliverySaveOutcome.Invalid,"مبلغ صفر باید صریحاً تأیید شود؛ تحویل حضوری فقط مبلغ صفر دارد.");
        if(input.Nationwide&&coverage.Count>0)return new(DeliverySaveOutcome.Invalid,"پوشش سراسری و فهرست محدوده‌های جداگانه را همزمان انتخاب نکنید.");
        if(input.IsEnabled&&!input.Nationwide&&coverage.Count==0)return new(DeliverySaveOutcome.Invalid,"برای فعال‌کردن روش، پوشش سراسری یا محدوده واقعی را تعیین کنید.");
        if(input.IsEnabled&&kind==DeliveryMethodKind.Pickup&&instructions is null)return new(DeliverySaveOutcome.Invalid,"برای تحویل حضوری، محل و توضیحات واقعی مراجعه را وارد کنید.");
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await LockAsync(ct);
            if(!await db.Users.AnyAsync(x=>x.Id==adminId,ct))return new(DeliverySaveOutcome.Forbidden,"دسترسی محدود است.");
            var row=input.Id>0?await db.DeliveryMethods.Include(x=>x.Coverage).SingleOrDefaultAsync(x=>x.Id==input.Id,ct):null;
            if(input.Id>0&&row is null)return new(DeliverySaveOutcome.NotFound,"روش ارسال پیدا نشد.");
            if(row is not null&&!Matches(row,input.Revision)||row is null&&!string.IsNullOrEmpty(input.Revision))
                return new(DeliverySaveOutcome.Conflict,"تنظیمات همزمان تغییر کرده؛ صفحه را تازه‌سازی کنید.");
            var nameKey=name.ToUpperInvariant();
            if(await db.DeliveryMethods.AnyAsync(x=>x.Name.ToUpper()==nameKey&&x.Id!=input.Id,ct))
                return new(DeliverySaveOutcome.Invalid,"روش دیگری با این نام وجود دارد.");
            var now=DateTime.UtcNow;
            if(row is null)
            {
                if(await db.DeliveryMethods.CountAsync(ct)>=DeliveryRules.MaximumMethods)return new(DeliverySaveOutcome.Invalid,"تعداد روش‌های ثبت‌شده بیش از حد مجاز است.");
                row=new DeliveryMethod{CreatedUtc=now};db.DeliveryMethods.Add(row);
            }
            row.Name=name;row.Kind=kind;row.FeeIrr=fee;row.ZeroFeeConfirmed=input.ZeroFeeConfirmed;row.Nationwide=input.Nationwide;
            row.IsEnabled=input.IsEnabled;row.SortOrder=input.SortOrder;row.Instructions=instructions;row.ModifiedUtc=now;row.ModifiedByAdminId=adminId;
            // Force a parent rowversion change even when ONLY coverage changed.
            if(row.Id>0)db.Entry(row).Property(x=>x.ModifiedUtc).IsModified=true;
            var incoming=coverage.ToDictionary(x=>(x.ProvinceKey,x.CityKey));
            foreach(var old in row.Coverage.ToList())
            {
                if(incoming.Remove((old.ProvinceKey,old.CityKey),out var value))
                {old.ProvinceName=value.ProvinceName;old.CityName=value.CityName;}
                else {row.Coverage.Remove(old);db.DeliveryCoverages.Remove(old);}
            }
            foreach(var value in incoming.Values)
                row.Coverage.Add(new DeliveryCoverage{ProvinceKey=value.ProvinceKey,CityKey=value.CityKey,ProvinceName=value.ProvinceName,CityName=value.CityName});
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return new(DeliverySaveOutcome.Saved,"روش ارسال ذخیره شد؛ پرداخت و ثبت سفارش واقعی با این تنظیم فعال نمی‌شود.");
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(DeliverySaveOutcome.Conflict,"تنظیمات ذخیره نشد؛ صفحه را تازه‌سازی کنید.");}
        catch(SqlException){db.ChangeTracker.Clear();return new(DeliverySaveOutcome.Conflict,"تنظیمات ذخیره نشد؛ دوباره تلاش کنید.");}
    }
}
