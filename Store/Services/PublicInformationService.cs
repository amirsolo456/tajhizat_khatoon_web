using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed record PublicInformationDefinition(PublicInformationKind Kind,string Slug,string Label);
public sealed record PublicInformationView(PublicInformationDefinition Definition,string Title,string? Summary,string Body,bool IsPublished,DateTime? PublishedUtc,DateTime ModifiedUtc,string Revision);
public sealed record PublicInformationLink(PublicInformationDefinition Definition,string Status);

public static class PublicInformationCatalog
{
    private static readonly IReadOnlyList<PublicInformationDefinition> AllDefinitions=Array.AsReadOnly(new[]
    {
        new PublicInformationDefinition(PublicInformationKind.About,"about","درباره خاتون"),
        new PublicInformationDefinition(PublicInformationKind.Contact,"contact","ارتباط با ما"),
        new PublicInformationDefinition(PublicInformationKind.Shipping,"shipping","روش‌های ارسال"),
        new PublicInformationDefinition(PublicInformationKind.Returns,"returns","مرجوعی کالا"),
        new PublicInformationDefinition(PublicInformationKind.Warranty,"warranty","ضمانت و خدمات"),
        new PublicInformationDefinition(PublicInformationKind.Privacy,"privacy","حریم خصوصی"),
        new PublicInformationDefinition(PublicInformationKind.Terms,"terms","شرایط خرید")
    });
    public static IReadOnlyList<PublicInformationDefinition> All=>AllDefinitions;
    public static PublicInformationDefinition? Find(string? slug)=>All.FirstOrDefault(x=>string.Equals(x.Slug,slug,StringComparison.Ordinal));
}
public sealed class PublicInformationInput
{
    public string? Title {get;set;}
    public string? Summary {get;set;}
    public string? Body {get;set;}
    public string? Revision {get;set;}
    public bool Attest {get;set;}
}
public enum PublicInformationAction { SaveDraft,Publish,Withdraw }
public enum PublicInformationOutcome { Saved,Invalid,Conflict,NotFound,Forbidden }
public sealed record PublicInformationResult(PublicInformationOutcome Outcome,string Message);

/// <summary>Fixed routes; public reads never select draft content or internal editor identity.</summary>
public sealed class PublicInformationService(KhatoonDbContext db)
{
    private Task<IReadOnlyList<PublicInformationDefinition>>? published;
    public Task<IReadOnlyList<PublicInformationDefinition>> PublishedAsync(CancellationToken ct)=>published??=ReadPublishedAsync(ct);
    private async Task<IReadOnlyList<PublicInformationDefinition>> ReadPublishedAsync(CancellationToken ct)
    {
        var kinds=await db.PublicInformationPages.AsNoTracking().Where(x=>x.IsPublished).Select(x=>x.Kind).ToListAsync(ct);
        return PublicInformationCatalog.All.Where(x=>kinds.Contains(x.Kind)).ToArray();
    }
    public async Task<IReadOnlyList<PublicInformationLink>> ListAsync(CancellationToken ct)
    {
        var rows=await db.PublicInformationPages.AsNoTracking().Select(x=>new{x.Kind,x.IsPublished}).ToListAsync(ct);
        return PublicInformationCatalog.All.Select(d=>new PublicInformationLink(d,rows.FirstOrDefault(x=>x.Kind==d.Kind) is {} row?(row.IsPublished?"published":"draft"):"missing")).ToArray();
    }
    public async Task<PublicInformationView?> ReadAsync(PublicInformationDefinition definition,bool publishedOnly,CancellationToken ct)
    {
        var row=await db.PublicInformationPages.AsNoTracking()
            .Where(x=>x.Kind==definition.Kind&&(!publishedOnly||x.IsPublished))
            .Select(x=>new{x.Title,x.Summary,x.Body,x.IsPublished,x.PublishedUtc,x.ModifiedUtc,x.RowVersion}).SingleOrDefaultAsync(ct);
        return row is null?null:new PublicInformationView(definition,row.Title,row.Summary,row.Body,row.IsPublished,row.PublishedUtc,row.ModifiedUtc,Convert.ToBase64String(row.RowVersion));
    }
    private static string Clean(string? value)=>(value??"").Replace("\r\n","\n").Replace('\r','\n').Trim();
    private static bool ValidText(string value,int max,bool multiline)=>value.Length<=max&&
        value.All(c=>!char.IsControl(c)||(multiline&&(c is '\n' or '\t')))&&
        !value.Any(c=>c is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069');
    public async Task<PublicInformationResult> SaveAsync(PublicInformationDefinition definition,PublicInformationInput input,PublicInformationAction action,long adminId,CancellationToken ct)
    {
        if(adminId<=0||!await db.Set<AdminUser>().AsNoTracking().AnyAsync(x=>x.Id==adminId,ct))
            return new(PublicInformationOutcome.Forbidden,"هویت مدیر معتبر نیست.");
        if(!Enum.IsDefined(action)||PublicInformationCatalog.Find(definition.Slug)!=definition)
            return new(PublicInformationOutcome.NotFound,"صفحه پیدا نشد.");
        var title=Clean(input.Title);var summary=Clean(input.Summary);var body=Clean(input.Body);
        if(action!=PublicInformationAction.Withdraw&&(!ValidText(title,120,false)||!ValidText(summary,300,false)||!ValidText(body,12000,true)))
            return new(PublicInformationOutcome.Invalid,"طول یا نویسه‌های اطلاعات معتبر نیست.");
        if(action==PublicInformationAction.Publish&&(!input.Attest||title.Length==0||body.Length==0))
            return new(PublicInformationOutcome.Invalid,"عنوان، متن و تأیید صحت و مجاز بودن انتشار اطلاعات الزامی است.");
        try
        {
            var row=await db.PublicInformationPages.SingleOrDefaultAsync(x=>x.Kind==definition.Kind,ct);
            if(row is null)
            {
                if(action==PublicInformationAction.Withdraw)return new(PublicInformationOutcome.NotFound,"صفحه پیدا نشد.");
                if(!string.IsNullOrEmpty(input.Revision))return new(PublicInformationOutcome.Conflict,"صفحه تغییر کرده است؛ دوباره بارگذاری کنید.");
                row=new PublicInformationPage{Kind=definition.Kind};db.PublicInformationPages.Add(row);
            }
            else if(input.Revision!=Convert.ToBase64String(row.RowVersion))
                return new(PublicInformationOutcome.Conflict,"صفحه تغییر کرده است؛ دوباره بارگذاری کنید.");
            var now=DateTime.UtcNow;
            if(action!=PublicInformationAction.Withdraw)
            {row.Title=title;row.Summary=summary.Length==0?null:summary;row.Body=body;}
            row.IsPublished=action==PublicInformationAction.Publish;
            row.PublishedUtc=row.IsPublished?now:null;
            row.ModifiedUtc=now;row.ModifiedByAdminId=adminId;
            await db.SaveChangesAsync(ct);published=null;
            return new(PublicInformationOutcome.Saved,row.IsPublished?"صفحه منتشر شد.":"صفحه به‌صورت پیش‌نویس ذخیره شد و عمومی نیست.");
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(PublicInformationOutcome.Conflict,"ذخیره انجام نشد؛ صفحه را تازه‌سازی کنید.");}
    }
}
