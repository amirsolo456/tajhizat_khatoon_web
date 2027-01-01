using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

// Only these fields may be bound from the address editor; the customer and default flag are server-owned.
public sealed class AddressInput
{
    public long Id { get; set; }
    public string? Revision { get; set; }
    public string? Title { get; set; }
    public string? RecipientName { get; set; }
    public string? RecipientPhone { get; set; }
    public string? Province { get; set; }
    public string? City { get; set; }
    public string? AddressLine { get; set; }
    public string? Plaque { get; set; }
    public string? Unit { get; set; }
    public string? PostalCode { get; set; }

    public static AddressInput From(CustomerAddress a)=>new()
    {
        Id=a.Id,Revision=Convert.ToBase64String(a.RowVersion),Title=a.Title,RecipientName=a.RecipientName,
        RecipientPhone=a.RecipientPhone,Province=a.Province,City=a.City,AddressLine=a.AddressLine,
        Plaque=a.Plaque,Unit=a.Unit,PostalCode=a.PostalCode
    };
}
public enum AddressOutcome { Saved, NotFound, Forbidden, Invalid, Conflict }
public sealed record AddressResult(AddressOutcome Outcome,string Message,IReadOnlyDictionary<string,string>? Errors=null);
public enum AddressChange { Save, Default, Delete }

public sealed class CustomerAddressService(KhatoonDbContext db)
{
    public const int MaximumAddresses=30;
    public Task<bool> IsActiveAsync(long customerId,CancellationToken ct)=>
        db.Customers.AsNoTracking().AnyAsync(c=>c.Id==customerId&&c.IsActive,ct);
    public Task<List<CustomerAddress>> ListAsync(long customerId,CancellationToken ct)=>
        db.CustomerAddresses.AsNoTracking().Where(a=>a.CustomerId==customerId&&a.Customer.IsActive)
            .OrderByDescending(a=>a.IsDefault).ThenBy(a=>a.Id).ToListAsync(ct);
    private Task LockAsync(long customerId,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={("KhatoonCustomerAddress:"+customerId.ToString(System.Globalization.CultureInfo.InvariantCulture))}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=5000;
        IF @result < 0 THROW 51003, 'Customer address lock unavailable', 1;",ct);
    private static bool MatchesRevision(CustomerAddress row,string? revision)
    {
        if(revision is null||revision.Length!=12)return false;
        Span<byte> bytes=stackalloc byte[8];
        return Convert.TryFromBase64String(revision,bytes,out var count)&&count==8&&bytes.SequenceEqual(row.RowVersion);
    }
    private static Dictionary<string,string> Validate(AddressInput input,CustomerAddress? existing)
    {
        var errors=new Dictionary<string,string>();
        string? Check(string? raw,string field,string label,int max,bool required=true)
        {
            var value=raw?.Trim();
            if(string.IsNullOrEmpty(value)){if(required)errors[field]=label+" را وارد کنید.";return null;}
            if(value.Length>max||value.Any(char.IsControl))errors[field]=label+" نامعتبر یا بیش از طول مجاز است.";
            return value;
        }
        input.Title=Check(input.Title,nameof(input.Title),"عنوان آدرس",80);
        input.RecipientName=Check(input.RecipientName,nameof(input.RecipientName),"نام تحویل‌گیرنده",200);
        // An existing owner/revision-bound legacy pair may be kept verbatim;
        // new addresses and changed destinations must use the reviewed list.
        var keepExisting=existing is not null&&string.Equals(input.Province,existing.Province,StringComparison.Ordinal)
            &&string.Equals(input.City,existing.City,StringComparison.Ordinal);
        input.Province=Check(input.Province,nameof(input.Province),"استان",100);
        input.City=Check(input.City,nameof(input.City),"شهر",100);
        if(keepExisting){input.Province=existing!.Province;input.City=existing.City;}
        else if(!IranAddressDirectory.ContainsProvince(input.Province))errors[nameof(input.Province)]="استان را از فهرست انتخاب کنید.";
        else if(!IranAddressDirectory.ContainsCity(input.Province,input.City))errors[nameof(input.City)]="شهر را از فهرست شهرهای همین استان انتخاب کنید.";
        input.AddressLine=Check(input.AddressLine?.Replace("\r\n"," ").Replace('\r',' ').Replace('\n',' '),nameof(input.AddressLine),"نشانی کامل",500);
        input.Plaque=Check(input.Plaque,nameof(input.Plaque),"پلاک",30,false);
        input.Unit=Check(input.Unit,nameof(input.Unit),"واحد",30,false);
        input.RecipientPhone=CustomerPhone.Normalize(input.RecipientPhone);
        if(input.RecipientPhone is null)errors[nameof(input.RecipientPhone)]="شماره موبایل ایران معتبر نیست.";
        input.PostalCode=CustomerPhone.Digits(input.PostalCode);
        if(input.PostalCode.Length!=10||input.PostalCode.Any(c=>c<'0'||c>'9'))errors[nameof(input.PostalCode)]="کد پستی باید دقیقاً ۱۰ رقم باشد.";
        return errors;
    }

    public async Task<AddressResult> ChangeAsync(long customerId,AddressChange change,long id,string? revision,AddressInput? input,CancellationToken ct)
    {
        if(id<0||id==0&&change!=AddressChange.Save)return new(AddressOutcome.NotFound,"آدرس پیدا نشد.");
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await LockAsync(customerId,ct);
            if(!await IsActiveAsync(customerId,ct))return new(AddressOutcome.Forbidden,"حساب مشتری فعال نیست.");
            var rows=await db.CustomerAddresses.Where(a=>a.CustomerId==customerId).OrderBy(a=>a.Id).ToListAsync(ct);
            var row=rows.SingleOrDefault(a=>a.Id==id);
            if(id>0&&row is null)return new(AddressOutcome.NotFound,"آدرس پیدا نشد.");
            if(row is not null&&!MatchesRevision(row,revision))return new(AddressOutcome.Conflict,"آدرس همزمان تغییر کرده است. صفحه را تازه‌سازی کنید.");
            var now=DateTime.UtcNow;
            if(change==AddressChange.Save)
            {
                if(input is null)return new(AddressOutcome.Invalid,"اطلاعات آدرس معتبر نیست.");
                var errors=Validate(input,row);
                if(errors.Count>0)return new(AddressOutcome.Invalid,"فیلدهای آدرس را اصلاح کنید.",errors);
                if(row is null)
                {
                    if(rows.Count>=MaximumAddresses)return new(AddressOutcome.Invalid,"حداکثر ۳۰ آدرس مجاز است.");
                    row=new CustomerAddress{CustomerId=customerId,CreatedUtc=now,IsDefault=rows.Count==0};
                    db.CustomerAddresses.Add(row);
                }
                row.Title=input.Title!;row.RecipientName=input.RecipientName!;row.RecipientPhone=input.RecipientPhone!;
                row.Province=input.Province!;row.City=input.City!;row.AddressLine=input.AddressLine!;
                row.Plaque=input.Plaque;row.Unit=input.Unit;row.PostalCode=input.PostalCode!;row.ModifiedUtc=now;
            }
            else if(change==AddressChange.Default)
            {
                if(!row!.IsDefault)
                {
                    // Clear the previous filtered unique index entry before making a different row default.
                    foreach(var previous in rows.Where(a=>a.IsDefault)){previous.IsDefault=false;previous.ModifiedUtc=now;}
                    await db.SaveChangesAsync(ct);
                    row.IsDefault=true;row.ModifiedUtc=now;
                }
            }
            else if(change==AddressChange.Delete)
            {
                db.CustomerAddresses.Remove(row!);
                if(row!.IsDefault)
                {
                    var next=rows.FirstOrDefault(a=>a.Id!=row.Id);
                    await db.SaveChangesAsync(ct);
                    if(next is not null){next.IsDefault=true;next.ModifiedUtc=now;}
                }
            }
            else return new(AddressOutcome.Invalid,"عملیات نامعتبر است.");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(AddressOutcome.Saved,change==AddressChange.Delete?"آدرس حذف شد.":change==AddressChange.Default?"آدرس پیش‌فرض به‌روز شد.":"آدرس ذخیره شد.");
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(AddressOutcome.Conflict,"آدرس ذخیره نشد؛ صفحه را تازه‌سازی کنید.");}
        catch(SqlException){db.ChangeTracker.Clear();return new(AddressOutcome.Conflict,"به‌روزرسانی آدرس انجام نشد؛ دوباره تلاش کنید.");}
    }
}
