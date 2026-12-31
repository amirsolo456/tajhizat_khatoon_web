using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed record StoreBrandingView(string LogoUrl,string Revision,bool IsDefault,SocialLinks? Social = null);

public sealed class StoreBrandingService(KhatoonDbContext db,MediaStorage media,ILogger<StoreBrandingService> logger)
{
    // One scoped read per page: header, footer, profile and admin use the same reference.
    private Task<StoreBrandingView>? current;
    public Task<StoreBrandingView> ReadAsync(CancellationToken ct)=>current??=ReadCoreAsync(ct);
    private async Task<StoreBrandingView> ReadCoreAsync(CancellationToken ct)
    {
        var row=await db.StoreBranding.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==1,ct);
        var revision=row is null?"":Convert.ToBase64String(row.RowVersion);
        var reference=row?.LogoReference;
        var links=SocialLinks.From(row);
        if(reference is null||reference==StoreBranding.DefaultLogo)return new(StoreBranding.DefaultLogo,revision,true,links);
        if(MediaStorage.IsReference(reference))
        {
            var thumbnail=CatalogMediaService.Thumb(reference);
            try
            {
                if(thumbnail is not null)
                {
                    using var file=media.Open(thumbnail);
                    if(file is not null)return new(MediaStorage.PublicUrl(thumbnail)!,revision,false,links);
                }
                using var full=media.Open(reference);
                if(full is not null)return new(MediaStorage.PublicUrl(reference)!,revision,false,links);
            }
            catch(IOException){logger.LogWarning("Configured storefront logo file is unavailable.");}
            catch(UnauthorizedAccessException){logger.LogWarning("Configured storefront logo cannot be read.");}
        }
        // Never render an untrusted external path or a broken uploaded image.
        return new(StoreBranding.DefaultLogo,revision,true,links);
    }
    public async Task<string?> SaveSocialAsync(SocialLinks links,string? revision,string adminId,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(adminId)||adminId.Length>100)return "هویت مدیر معتبر نیست.";
        if(!links.TryValidate(out var normalized))return "نشانی شبکه اجتماعی معتبر نیست.";
        try
        {
            var row=await db.StoreBranding.SingleOrDefaultAsync(x=>x.Id==1,ct);
            if(row is null)
            {
                if(!string.IsNullOrEmpty(revision))return "تنظیمات تغییر کرده؛ صفحه را تازه‌سازی کنید.";
                row=new StoreBranding{Id=1};db.StoreBranding.Add(row);
            }
            else if(revision!=Convert.ToBase64String(row.RowVersion))return "تنظیمات تغییر کرده؛ صفحه را تازه‌سازی کنید.";
            row.InstagramUrl=normalized.Instagram;row.WhatsAppUrl=normalized.WhatsApp;
            row.YouTubeUrl=normalized.YouTube;row.RubikaUrl=normalized.Rubika;
            row.ModifiedUtc=DateTime.UtcNow;row.ModifiedBy=adminId;
            await db.SaveChangesAsync(ct);current=null;return null;
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return "ذخیره انجام نشد؛ صفحه را تازه‌سازی کنید.";}
        catch(SqlException){db.ChangeTracker.Clear();return "ذخیره انجام نشد؛ دوباره تلاش کنید.";}
    }
    public async Task<string?> SaveAsync(IFormFile? file,string? revision,string adminId,CancellationToken ct)
    {
        if(file is null)return "فایل تصویر لوگو را انتخاب کنید.";
        if(string.IsNullOrWhiteSpace(adminId)||adminId.Length>100)return "هویت مدیر معتبر نیست.";
        try
        {
            var row=await db.StoreBranding.SingleOrDefaultAsync(x=>x.Id==1,ct);
            if(row is null)
            {
                if(!string.IsNullOrEmpty(revision))return "تنظیم لوگو تغییر کرده؛ صفحه را تازه‌سازی کنید.";
                row=new StoreBranding{Id=1};db.StoreBranding.Add(row);
            }
            else if(revision!=Convert.ToBase64String(row.RowVersion))return "تنظیم لوگو تغییر کرده؛ صفحه را تازه‌سازی کنید.";
            // Full immutable image and thumbnail are written before publishing their DB reference.
            var uploaded=await media.SaveAsync(file,ct);
            row.LogoReference=uploaded.FileReference;row.ModifiedUtc=DateTime.UtcNow;row.ModifiedBy=adminId;
            await db.SaveChangesAsync(ct);
            current=null;
            return null;
        }
        catch(MediaValidationException e){return e.Message;}
        catch(DbUpdateException){db.ChangeTracker.Clear();return "ذخیره لوگو انجام نشد؛ ممکن است مدیر دیگری تغییر داده باشد. صفحه را تازه‌سازی کنید.";}
        catch(SqlException){db.ChangeTracker.Clear();return "ذخیره لوگو انجام نشد؛ دوباره تلاش کنید.";}
        catch(IOException){return "ذخیره فایل انجام نشد؛ فضای ذخیره‌سازی را بررسی کنید.";}
        catch(UnauthorizedAccessException){return "فضای ذخیره‌سازی در دسترس نیست.";}
    }
}
