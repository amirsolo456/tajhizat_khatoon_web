using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class ReviewInput
{
    public int Rating {get;set;}
    public string? Text {get;set;}
    public bool PublicConsent {get;set;}
    public string? Revision {get;set;}
}
public sealed record PublicReview(string ProductSlug,string ProductName,string Name,int Rating,string Text,DateTime SubmittedUtc);
public sealed record ProductReviewPresentation(string Slug,ProductReviewPage Listing);
public sealed record ProductReviewPage(IReadOnlyList<PublicReview> Items,int Page,int Pages,int Total,double? Average);
public sealed record OwnReview(long Id,string ProductSlug,string ProductName,int Rating,string Text,ReviewStatus Status,bool PublicConsent,string Revision,string? Reason,DateTime SubmittedUtc,bool ProductAvailable);
public sealed record OwnReviewEditor(string ProductSlug,string ProductName,bool ProductAvailable,string PublicName,OwnReview? Review);
public sealed record AdminReview(long Id,string ProductSlug,string ProductName,string Name,int Rating,string Text,ReviewStatus Status,bool PublicConsent,string Revision,string? Reason,DateTime SubmittedUtc,DateTime? ModeratedUtc,bool Selected,bool Eligible);
public sealed record ReviewListing<T>(IReadOnlyList<T> Items,int Page,int Pages,int Total);
public enum ReviewOutcome { Saved, Invalid, Conflict, Forbidden, NotFound, Limited }
public sealed record ReviewResult(ReviewOutcome Outcome,string Message);

public static partial class ProductReviewRules
{
    public const int MaximumLength=1000;
    [GeneratedRegex(@"(?:https?\s*[:：]|www\s*\.|(?:[a-z0-9-]+\.)+(?:com|ir|net|org|io|shop|me|co|info|app)\b|\S+@\S+)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex ContactLink();
    [GeneratedRegex(@"(?<![0-9])(?:(?:\+?98|0098|0)[1-9][0-9]{9}|9[0-9]{9}|\+[0-9]{10,15})(?![0-9])",RegexOptions.CultureInvariant)]
    private static partial Regex PhoneNumber();
    [GeneratedRegex(@"(?<=\d)[\s\-().\u200c]+(?=\d)",RegexOptions.CultureInvariant)]
    private static partial Regex NumberSeparator();

    public static string? Normalize(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Length>MaximumLength*2)return null;
        string value;
        try{value=raw.Replace("\r\n","\n").Replace('\r','\n').Trim().Normalize(NormalizationForm.FormKC);}
        catch(ArgumentException){return null;}
        if(value.Length<10||value.Length>MaximumLength)return null;
        foreach(var rune in value.EnumerateRunes())
        {
            var category=Rune.GetUnicodeCategory(rune);
            if((category==UnicodeCategory.Control&&rune.Value!='\n')||
                (category==UnicodeCategory.Format&&rune.Value!=0x200C))return null;
        }
        // Reject obvious contact details, including mixed Persian/Arabic digits and separators.
        // Ordinary dimensions, wattage and SKU-like shorter numeric strings remain valid.
        var digits=NumberSeparator().Replace(CustomerPhone.Digits(value),"");
        if(ContactLink().IsMatch(value)||PhoneNumber().IsMatch(digits))return null;
        return value;
    }
    public static string Label(ReviewStatus status)=>status switch
    {
        ReviewStatus.Pending=>"در انتظار بررسی",
        ReviewStatus.Approved=>"تأیید شده",
        ReviewStatus.Rejected=>"منتشر نشده",
        ReviewStatus.Withdrawn=>"پس گرفته شده",
        _=>"نامشخص"
    };
    public static string NormalizeStatus(string? value)=>value?.ToLowerInvariant() switch
    {
        "approved"=>"approved","rejected"=>"rejected","withdrawn"=>"withdrawn","all"=>"all",_=>"pending"
    };
}

public sealed class ProductReviewService(KhatoonDbContext db)
{
    public const int PageSize=8;
    private IQueryable<ProductReview> PublicQuery()
    {
        var published=EfCatalog.Published(db);
        return db.ProductReviews.AsNoTracking().Where(r=>r.Status==ReviewStatus.Approved&&r.PublicConsent&&r.Customer.IsActive&&
            published.Any(p=>p.Id==r.ProductId));
    }
    private sealed record PublicRow(string Slug,string ProductName,string? DisplayName,DateTime? Consent,int Rating,string Text,DateTime SubmittedUtc);
    // No phone, private Name, customer primary key, or moderation reason enters this projection.
    private static IQueryable<PublicRow> PublicProjection(IQueryable<ProductReview> q)=>q.Select(r=>new PublicRow(
        r.Product.Slug,r.Product.PersianName,r.Customer.DisplayName,r.Customer.DisplayNameConsentUtc,r.Rating,r.Text,r.SubmittedUtc));
    private static PublicReview ToPublic(PublicRow row)=>new(row.Slug,row.ProductName,
        CustomerDisplayNameRules.PublicAttribution(row.DisplayName,row.Consent),row.Rating,row.Text,row.SubmittedUtc);
    private static (int Page,int Pages) Pages(int total,int requested,int size=PageSize)
    {var pages=Math.Max(1,(int)Math.Ceiling(total/(double)size));return (Math.Clamp(requested,1,pages),pages);}
    public async Task<ProductReviewPage> ReadProductAsync(string slug,int requested,CancellationToken ct)
    {
        var q=PublicQuery().Where(r=>r.Product.Slug==slug);
        var total=await q.CountAsync(ct);var (page,pages)=Pages(total,requested);
        var average=await q.Select(r=>(double?)r.Rating).AverageAsync(ct);
        var rows=await PublicProjection(q.OrderByDescending(r=>r.SubmittedUtc).ThenByDescending(r=>r.Id).Skip((page-1)*PageSize).Take(PageSize)).ToListAsync(ct);
        return new(rows.Select(ToPublic).ToArray(),page,pages,total,average);
    }
    public async Task<IReadOnlyList<PublicReview>> FeaturedAsync(CancellationToken ct)
    {
        var rows=await PublicProjection(PublicQuery().Where(r=>r.FeaturedUtc!=null)
            .OrderByDescending(r=>r.FeaturedUtc).ThenByDescending(r=>r.Id).Take(3)).ToListAsync(ct);
        return rows.Select(ToPublic).ToArray();
    }
    public Task<bool> IsActiveAsync(long id,CancellationToken ct)=>db.Customers.AsNoTracking().AnyAsync(c=>c.Id==id&&c.IsActive,ct);
    private sealed record OwnerRow(long Id,string Slug,string ProductName,int Rating,string Text,ReviewStatus Status,bool Consent,byte[] Revision,string? Reason,DateTime SubmittedUtc,bool Available);
    private IQueryable<OwnerRow> OwnerProjection(IQueryable<ProductReview> q)
    {
        var published=EfCatalog.Published(db);
        return q.Select(r=>new OwnerRow(r.Id,r.Product.Slug,r.Product.PersianName,r.Rating,r.Text,r.Status,r.PublicConsent,
            r.RowVersion,r.ModerationReason,r.SubmittedUtc,published.Any(p=>p.Id==r.ProductId)));
    }
    private static OwnReview ToOwner(OwnerRow r)=>new(r.Id,r.Slug,r.ProductName,r.Rating,r.Text,r.Status,r.Consent,Convert.ToBase64String(r.Revision),r.Reason,r.SubmittedUtc,r.Available);
    public async Task<ReviewListing<OwnReview>?> ListOwnerAsync(long customerId,int requested,CancellationToken ct)
    {
        if(!await IsActiveAsync(customerId,ct))return null;
        var q=db.ProductReviews.AsNoTracking().Where(r=>r.CustomerId==customerId);
        var total=await q.CountAsync(ct);var (page,pages)=Pages(total,requested);
        var rows=await OwnerProjection(q.OrderByDescending(r=>r.ModifiedUtc).ThenByDescending(r=>r.Id).Skip((page-1)*PageSize).Take(PageSize)).ToListAsync(ct);
        return new(rows.Select(ToOwner).ToArray(),page,pages,total);
    }
    public async Task<OwnReviewEditor?> ReadOwnerAsync(long customerId,string slug,CancellationToken ct)
    {
        var owner=await db.Customers.AsNoTracking().Where(c=>c.Id==customerId&&c.IsActive)
            .Select(c=>new {c.DisplayName,c.DisplayNameConsentUtc}).SingleOrDefaultAsync(ct);
        if(owner is null)return null;
        var published=EfCatalog.Published(db);
        var product=await db.Products.AsNoTracking().Where(p=>p.Slug==slug)
            .Select(p=>new{p.Id,p.Slug,p.PersianName,Available=published.Any(x=>x.Id==p.Id)}).SingleOrDefaultAsync(ct);
        if(product is null)return null;
        var row=await OwnerProjection(db.ProductReviews.AsNoTracking().Where(r=>r.ProductId==product.Id&&r.CustomerId==customerId)).SingleOrDefaultAsync(ct);
        if(!product.Available&&row is null)return null;
        return new(product.Slug,product.PersianName,product.Available,
            CustomerDisplayNameRules.PublicAttribution(owner.DisplayName,owner.DisplayNameConsentUtc),row is null?null:ToOwner(row));
    }
    private static bool RevisionMatches(ProductReview r,string? revision)
    {
        if(revision is null||revision.Length!=12)return false;
        Span<byte> bytes=stackalloc byte[8];
        return Convert.TryFromBase64String(revision,bytes,out var count)&&count==8&&bytes.SequenceEqual(r.RowVersion);
    }
    private Task LockAsync(long customerId,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={("KhatoonProductReview:"+customerId.ToString(CultureInfo.InvariantCulture))}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=5000;
        IF @result < 0 THROW 51007, 'Product review lock unavailable', 1;",ct);
    public async Task<ReviewResult> SaveAsync(long customerId,string slug,ReviewInput input,CancellationToken ct)
    {
        var text=ProductReviewRules.Normalize(input.Text);
        if(input.Rating<1||input.Rating>5||text is null||!input.PublicConsent)
            return new(ReviewOutcome.Invalid,"امتیاز ۱ تا ۵، متن ۱۰ تا ۱۰۰۰ نویسه بدون اطلاعات تماس و رضایت انتشار را وارد کنید.");
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await LockAsync(customerId,ct);
            if(!await IsActiveAsync(customerId,ct))return new(ReviewOutcome.Forbidden,"حساب مشتری فعال نیست.");
            var product=await EfCatalog.Published(db).Where(p=>p.Slug==slug).Select(p=>new{p.Id}).SingleOrDefaultAsync(ct);
            if(product is null)return new(ReviewOutcome.NotFound,"محصول برای ثبت نظر در دسترس نیست.");
            var row=await db.ProductReviews.SingleOrDefaultAsync(r=>r.CustomerId==customerId&&r.ProductId==product.Id,ct);
            if(row is null&&!string.IsNullOrEmpty(input.Revision)||row is not null&&!RevisionMatches(row,input.Revision))
                return new(ReviewOutcome.Conflict,"نظر همزمان تغییر کرده است. صفحه را تازه‌سازی کنید.");
            var now=DateTime.UtcNow;
            if(await db.ProductReviews.AnyAsync(r=>r.CustomerId==customerId&&r.SubmittedUtc>now.AddSeconds(-60),ct))
                return new(ReviewOutcome.Limited,"برای ثبت دوباره نظر، ۶۰ ثانیه صبر کنید.");
            if(row is null)
            {
                if(await db.ProductReviews.CountAsync(r=>r.CustomerId==customerId&&r.CreatedUtc>now.AddDays(-1),ct)>=5)
                    return new(ReviewOutcome.Limited,"در هر ۲۴ ساعت حداکثر پنج نظر جدید می‌توانید ثبت کنید.");
                row=new ProductReview{ProductId=product.Id,CustomerId=customerId,CreatedUtc=now};db.ProductReviews.Add(row);
            }
            row.Rating=input.Rating;row.Text=text;row.PublicConsent=true;row.Status=ReviewStatus.Pending;
            row.SubmittedUtc=now;row.ModifiedUtc=now;row.FeaturedUtc=null;row.ModeratedUtc=null;row.ModeratedByAdminId=null;row.ModerationReason=null;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return new(ReviewOutcome.Saved,"نظر شما ثبت شد و پس از بررسی منتشر می‌شود.");
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(ReviewOutcome.Conflict,"نظر ذخیره نشد؛ صفحه را تازه‌سازی کنید.");}
        catch(SqlException){db.ChangeTracker.Clear();return new(ReviewOutcome.Conflict,"نظر ذخیره نشد؛ دوباره تلاش کنید.");}
    }
    public async Task<ReviewResult> WithdrawAsync(long customerId,string slug,string? revision,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await LockAsync(customerId,ct);
            if(!await IsActiveAsync(customerId,ct))return new(ReviewOutcome.Forbidden,"حساب مشتری فعال نیست.");
            var row=await db.ProductReviews.SingleOrDefaultAsync(r=>r.CustomerId==customerId&&r.Product.Slug==slug,ct);
            if(row is null)return new(ReviewOutcome.NotFound,"نظر پیدا نشد.");
            if(!RevisionMatches(row,revision))return new(ReviewOutcome.Conflict,"نظر همزمان تغییر کرده است. صفحه را تازه‌سازی کنید.");
            row.Status=ReviewStatus.Withdrawn;row.PublicConsent=false;row.FeaturedUtc=null;row.ModifiedUtc=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return new(ReviewOutcome.Saved,"نظر شما از نمایش عمومی خارج شد.");
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(ReviewOutcome.Conflict,"نظر تغییر کرده است؛ صفحه را تازه‌سازی کنید.");}
        catch(SqlException){db.ChangeTracker.Clear();return new(ReviewOutcome.Conflict,"نظر تغییر نکرد؛ دوباره تلاش کنید.");}
    }

    private sealed record AdminRow(long Id,string Slug,string ProductName,string? DisplayName,DateTime? Consent,int Rating,string Text,ReviewStatus Status,bool PublicConsent,byte[] Revision,string? Reason,DateTime SubmittedUtc,DateTime? ModeratedUtc,bool Selected,bool Eligible);
    public async Task<ReviewListing<AdminReview>> ListAdminAsync(string? status,string? query,int requested,CancellationToken ct)
    {
        var q=db.ProductReviews.AsNoTracking();
        var state=ProductReviewRules.NormalizeStatus(status);
        if(state!="all"&&Enum.TryParse<ReviewStatus>(state,true,out var parsed))q=q.Where(r=>r.Status==parsed);
        var term=CatalogRules.SearchText(query);
        if(term.Length>0)q=q.Where(r=>r.Product.PersianName.Contains(term)||r.Product.Slug.Contains(term)||r.Text.Contains(term));
        var total=await q.CountAsync(ct);var(page,pages)=Pages(total,requested,20);
        var published=EfCatalog.Published(db);
        var rows=await q.OrderByDescending(r=>r.SubmittedUtc).ThenByDescending(r=>r.Id).Skip((page-1)*20).Take(20)
            .Select(r=>new AdminRow(r.Id,r.Product.Slug,r.Product.PersianName,r.Customer.DisplayName,r.Customer.DisplayNameConsentUtc,
                r.Rating,r.Text,r.Status,r.PublicConsent,r.RowVersion,r.ModerationReason,r.SubmittedUtc,r.ModeratedUtc,r.FeaturedUtc!=null,
                r.Customer.IsActive&&published.Any(p=>p.Id==r.ProductId))).ToListAsync(ct);
        return new(rows.Select(r=>new AdminReview(r.Id,r.Slug,r.ProductName,CustomerDisplayNameRules.PublicAttribution(r.DisplayName,r.Consent),
            r.Rating,r.Text,r.Status,r.PublicConsent,Convert.ToBase64String(r.Revision),r.Reason,r.SubmittedUtc,r.ModeratedUtc,r.Selected,r.Eligible)).ToArray(),page,pages,total);
    }
    public async Task<ReviewResult> ModerateAsync(long adminId,long id,string? revision,string? action,string? reason,CancellationToken ct)
    {
        if(adminId<=0)return new(ReviewOutcome.Forbidden,"دسترسی محدود است.");
        reason=reason?.Trim();
        if(reason is {Length:>300}||reason?.Any(char.IsControl)==true)return new(ReviewOutcome.Invalid,"دلیل بررسی حداکثر ۳۰۰ نویسه است.");
        try
        {
            var row=await db.ProductReviews.SingleOrDefaultAsync(r=>r.Id==id,ct);
            if(row is null)return new(ReviewOutcome.NotFound,"نظر پیدا نشد.");
            if(!RevisionMatches(row,revision))return new(ReviewOutcome.Conflict,"نظر همزمان تغییر کرده است. صفحه را تازه‌سازی کنید.");
            var eligible=await IsActiveAsync(row.CustomerId,ct)&&await EfCatalog.Published(db).AnyAsync(p=>p.Id==row.ProductId,ct);
            var now=DateTime.UtcNow;
            switch(action)
            {
                case "approve" when row.Status==ReviewStatus.Pending&&row.PublicConsent&&eligible:
                    row.Status=ReviewStatus.Approved;row.ModerationReason=null;row.FeaturedUtc=null;break;
                case "reject" when row.Status==ReviewStatus.Pending&&!string.IsNullOrWhiteSpace(reason):
                case "hide" when row.Status==ReviewStatus.Approved&&!string.IsNullOrWhiteSpace(reason):
                    row.Status=ReviewStatus.Rejected;row.ModerationReason=reason;row.FeaturedUtc=null;break;
                case "select" when row.Status==ReviewStatus.Approved&&row.PublicConsent&&eligible:
                    row.FeaturedUtc=now;break;
                case "unselect" when row.FeaturedUtc.HasValue:
                    row.FeaturedUtc=null;break;
                default:return new(ReviewOutcome.Invalid,"این عملیات در وضعیت فعلی مجاز نیست؛ برای رد یا پنهان‌کردن نظر دلیل لازم است.");
            }
            row.ModeratedUtc=now;row.ModeratedByAdminId=adminId;row.ModifiedUtc=now;
            await db.SaveChangesAsync(ct);
            return new(ReviewOutcome.Saved,"وضعیت نظر ذخیره شد.");
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(ReviewOutcome.Conflict,"نظر همزمان تغییر کرده است. صفحه را تازه‌سازی کنید.");}
        catch(SqlException){db.ChangeTracker.Clear();return new(ReviewOutcome.Conflict,"عملیات انجام نشد؛ دوباره تلاش کنید.");}
    }
}
