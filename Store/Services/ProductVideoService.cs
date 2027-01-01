using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed record StoredVideo(string FileReference,string PosterReference,int DurationSeconds,int Width,int Height,long SizeBytes);
public sealed record VideoRow(long Id,string Reference,string Poster,string Title,int Order,int DurationSeconds,long SizeBytes);
public sealed class VideoInput
{
    public long Revision {get;set;}
    public long? VideoId {get;set;}
    public string? Title {get;set;}
    public int Order {get;set;}
    public IFormFile? File {get;set;}
}

public interface IVideoStorage
{
    Task<StoredVideo> SaveAsync(IFormFile file,CancellationToken ct);
    FileStream? Open(string reference);
}

public sealed class ProductVideoService(KhatoonDbContext db,IVideoStorage storage)
{
    public async Task<IReadOnlyList<VideoRow>> ListAsync(long productId,CancellationToken ct)=>
        await db.ProductVideos.AsNoTracking().Where(v=>v.ProductId==productId&&v.IsActive&&!v.IsArchived)
            .OrderBy(v=>v.DisplayOrder).ThenBy(v=>v.Id).Take(5)
            .Select(v=>new VideoRow(v.Id,v.FileReference,v.PosterReference,v.Title,v.DisplayOrder,v.DurationSeconds,v.SizeBytes)).ToListAsync(ct);

    public async Task<CatalogAdminResult> ChangeAsync(long productId,VideoInput input,bool remove,CancellationToken ct)
    {
        var product=await db.Products.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==productId,ct);
        if(product is null||product.IsArchived||product.ModifiedUtc.Ticks!=input.Revision)
            return CatalogAdminResult.Reject("","محصول تغییر کرده یا در دسترس نیست؛ صفحه را دوباره باز کنید.");
        var title=input.Title?.Trim();
        if(!remove&&(string.IsNullOrWhiteSpace(title)||title.Length>300||input.Order<0||input.Order>10000))
            return CatalogAdminResult.Reject("","عنوان و ترتیب معتبر وارد کنید.");
        if(input.VideoId.HasValue&&!await db.ProductVideos.AnyAsync(v=>v.Id==input.VideoId&&v.ProductId==productId&&v.IsActive&&!v.IsArchived,ct))
            return CatalogAdminResult.Reject("","فیلم متعلق به این محصول نیست یا بایگانی شده است.");
        if(remove&&!input.VideoId.HasValue)return CatalogAdminResult.Reject("","فیلم انتخاب نشده است.");
        if(!remove&&!input.VideoId.HasValue&&input.File is null)return CatalogAdminResult.Reject("","انتخاب فایل فیلم ضروری است.");
        if(!input.VideoId.HasValue&&await db.ProductVideos.CountAsync(v=>v.ProductId==productId&&v.IsActive&&!v.IsArchived,ct)>=5)
            return CatalogAdminResult.Reject("","حداکثر ۵ فیلم برای هر محصول مجاز است.");
        try
        {
            var uploaded=!remove&&input.File is not null?await storage.SaveAsync(input.File,ct):null;
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            product=await db.Products.SingleOrDefaultAsync(p=>p.Id==productId,ct);
            if(product is null||product.IsArchived||product.ModifiedUtc.Ticks!=input.Revision)
                return CatalogAdminResult.Reject("","محصول تغییر کرده است؛ صفحه را دوباره باز کنید.");
            var rows=await db.ProductVideos.Where(v=>v.ProductId==productId&&v.IsActive&&!v.IsArchived).ToListAsync(ct);
            var video=rows.SingleOrDefault(x=>x.Id==input.VideoId);
            if(input.VideoId.HasValue&&video is null)return CatalogAdminResult.Reject("","فیلم در دسترس نیست.");
            if(remove)
            {
                if(video is null)return CatalogAdminResult.Reject("","فیلم انتخاب نشده است.");
                video.IsActive=false;video.IsArchived=true;
            }
            else
            {
                if(video is null)
                {
                    if(rows.Count>=5||uploaded is null)return CatalogAdminResult.Reject("","حداکثر ۵ فیلم برای هر محصول مجاز است.");
                    video=new ProductVideo{ProductId=productId};db.ProductVideos.Add(video);
                }
                if(uploaded is not null)
                {
                    video.FileReference=uploaded.FileReference;video.PosterReference=uploaded.PosterReference;
                    video.DurationSeconds=uploaded.DurationSeconds;video.PixelWidth=uploaded.Width;video.PixelHeight=uploaded.Height;video.SizeBytes=uploaded.SizeBytes;
                }
                video.Title=title!;video.DisplayOrder=input.Order;
            }
            product.ModifiedUtc=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(productId);
        }
        catch(MediaValidationException e){return CatalogAdminResult.Reject("",e.Message);}
        catch(IOException){return CatalogAdminResult.Reject("","ذخیره فیلم انجام نشد؛ فضای ذخیره‌سازی را بررسی کنید.");}
        catch(UnauthorizedAccessException){return CatalogAdminResult.Reject("","فضای ذخیره‌سازی در دسترس نیست.");}
        catch(DbUpdateException){return CatalogAdminResult.Reject("","ثبت فیلم انجام نشد؛ صفحه را دوباره باز کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","تغییر همزمان یا خطای موقت؛ دوباره تلاش کنید.");}
    }

    public async Task<bool> IsVisibleAsync(string reference,bool administrator,CancellationToken ct)
    {
        if(!VideoReferences.IsReference(reference))return false;
        return await db.ProductVideos.AsNoTracking().AnyAsync(v=>(v.FileReference==reference||v.PosterReference==reference)&&v.IsActive&&!v.IsArchived&&
            (administrator||!v.Product.Slug.StartsWith(PaymentPilot.Prefix)&&v.Product.IsPublished&&v.Product.IsActive&&!v.Product.IsArchived&&
            v.Product.ProductCategories.Any(c=>c.Category.IsActive&&!c.Category.IsArchived)&&v.Product.Variants.Any(x=>x.IsActive&&!x.IsArchived&&x.RetailPriceIrr>0)),ct);
    }
}
