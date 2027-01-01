using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed record MediaRow(long Id,string Reference,string? Thumbnail,string Alt,int Order,bool Featured);
public sealed record MediaEditor(string Name,long Revision,bool Archived,IReadOnlyList<MediaRow> Rows);
public sealed class MediaInput
{
    public long Revision { get; set; }
    public long? ImageId { get; set; }
    public string? Alt { get; set; }
    public int Order { get; set; }
    public bool Featured { get; set; }
    public IFormFile? File { get; set; }
}

public sealed class CatalogMediaService(KhatoonDbContext db, MediaStorage storage)
{
    public static bool ValidKind(string kind) => kind is "product" or "category" or "brand";

    private async Task<AuditedEntity?> EntityAsync(string kind,long id,bool tracking,CancellationToken ct)
    {
        return kind switch
        {
            "product" => await (tracking?db.Products:db.Products.AsNoTracking()).SingleOrDefaultAsync(x=>x.Id==id,ct),
            "category" => await (tracking?db.Categories:db.Categories.AsNoTracking()).SingleOrDefaultAsync(x=>x.Id==id,ct),
            "brand" => await (tracking?db.Brands:db.Brands.AsNoTracking()).SingleOrDefaultAsync(x=>x.Id==id,ct),
            _=>null
        };
    }

    private static string Name(AuditedEntity entity) => entity switch
    {
        Data.Product p=>p.PersianName,Data.Category c=>c.DisplayName,Brand b=>b.Name,_=>""
    };
    public static string? Thumb(string? reference) => MediaStorage.IsReference(reference) && !reference!.EndsWith("-thumb.webp",StringComparison.Ordinal)
        ? reference[..^5]+"-thumb.webp" : reference;

    public async Task<MediaEditor?> GetAsync(string kind,long id,CancellationToken ct)
    {
        var entity=await EntityAsync(kind,id,false,ct);
        if(entity is null)return null;
        IReadOnlyList<MediaRow> rows;
        if(entity is Data.Product)
            rows=await db.ProductImages.AsNoTracking().Where(x=>x.ProductId==id&&x.IsActive&&!x.IsArchived)
                .OrderByDescending(x=>x.IsFeatured).ThenBy(x=>x.DisplayOrder).ThenBy(x=>x.Id)
                .Select(x=>new MediaRow(x.Id,x.FileReference,x.DerivativeReference,x.AlternativeText??"",x.DisplayOrder,x.IsFeatured)).ToListAsync(ct);
        else
        {
            var reference=entity is Data.Category cat?cat.ImageReference:((Brand)entity).LogoReference;
            rows=string.IsNullOrWhiteSpace(reference)?[]:[new(0,reference,Thumb(reference),Name(entity),0,true)];
        }
        return new(Name(entity),entity.ModifiedUtc.Ticks,entity.IsArchived,rows);
    }

    public async Task<CatalogAdminResult> SaveAsync(string kind,long id,MediaInput input,bool remove,CancellationToken ct)
    {
        var entity=await EntityAsync(kind,id,false,ct);
        if(entity is null||entity.IsArchived||entity.ModifiedUtc.Ticks!=input.Revision)
            return CatalogAdminResult.Reject("","رکورد تغییر کرده یا در دسترس نیست؛ صفحه را دوباره باز کنید.");
        var alt=input.Alt?.Trim();
        if(kind=="product"&&!remove&&(string.IsNullOrWhiteSpace(alt)||alt.Length>300||input.Order<0||input.Order>10000))
            return CatalogAdminResult.Reject("","متن جایگزین (۱ تا ۳۰۰ نویسه) و ترتیب معتبر وارد کنید.");
        if(!remove&&input.File is null&&(kind!="product"||input.ImageId is null))
            return CatalogAdminResult.Reject("","انتخاب فایل تصویر ضروری است.");
        if(kind=="product"&&input.ImageId.HasValue&&!await db.ProductImages.AnyAsync(x=>x.Id==input.ImageId&&x.ProductId==id&&x.IsActive&&!x.IsArchived,ct))
            return CatalogAdminResult.Reject("","تصویر متعلق به این محصول نیست یا بایگانی شده است.");
        if(kind=="product"&&remove&&!input.ImageId.HasValue)return CatalogAdminResult.Reject("","تصویر انتخاب نشده است.");
        if(kind=="product"&&!remove&&!input.ImageId.HasValue)
        {
            if(input.Featured&&await db.ProductImages.AnyAsync(x=>x.ProductId==id&&x.IsActive&&!x.IsArchived&&x.IsFeatured,ct))
                return CatalogAdminResult.Reject("","تصویر کارت قبلاً تعیین شده است؛ همان تصویر را جایگزین کنید.");
            if(!input.Featured&&await db.ProductImages.CountAsync(x=>x.ProductId==id&&x.IsActive&&!x.IsArchived&&!x.IsFeatured,ct)>=20)
                return CatalogAdminResult.Reject("","حداکثر ۲۰ تصویر برای گالری مجاز است.");
        }
        try
        {
            // Validate and create immutable derivatives before opening the SQL transaction.
            // If SQL fails, an unreferenced file stays inaccessible; maintenance may safely reconcile it later.
            var uploaded=!remove&&input.File is not null?await storage.SaveAsync(input.File,ct):null;
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            entity=await EntityAsync(kind,id,true,ct);
            if(entity is null||entity.IsArchived||entity.ModifiedUtc.Ticks!=input.Revision)
                return CatalogAdminResult.Reject("","رکورد تغییر کرده است؛ صفحه را دوباره باز کنید.");
            if(entity is Data.Product)
            {
                var images=await db.ProductImages.Where(x=>x.ProductId==id&&x.IsActive&&!x.IsArchived).ToListAsync(ct);
                var image=images.SingleOrDefault(x=>x.Id==input.ImageId);
                if(input.ImageId.HasValue&&image is null)return CatalogAdminResult.Reject("","تصویر در دسترس نیست.");
                if(remove)
                {
                    if(image is null)return CatalogAdminResult.Reject("","تصویر در دسترس نیست.");
                    image.IsActive=false;image.IsArchived=true;image.IsFeatured=false;images.Remove(image);
                }
                else
                {
                    if(image is null)
                    {
                        if(uploaded is null)return CatalogAdminResult.Reject("","انتخاب فایل ضروری است.");
                        if(input.Featured&&images.Any(x=>x.IsFeatured))return CatalogAdminResult.Reject("","تصویر کارت قبلاً تعیین شده است؛ آن را جایگزین کنید.");
                        if(!input.Featured&&images.Count(x=>!x.IsFeatured)>=20)return CatalogAdminResult.Reject("","حداکثر ۲۰ تصویر گالری مجاز است.");
                        image=new ProductImage{ProductId=id};db.ProductImages.Add(image);images.Add(image);
                    }
                    else if(image.IsFeatured!=input.Featured)return CatalogAdminResult.Reject("","نوع تصویر کارت یا گالری قابل تغییر نیست؛ از بخش مربوط استفاده کنید.");
                    if(uploaded is not null){image.FileReference=uploaded.FileReference;image.DerivativeReference=uploaded.DerivativeReference;}
                    image.AlternativeText=alt;image.DisplayOrder=input.Featured?0:input.Order;image.IsFeatured=input.Featured;
                    if(input.Featured)foreach(var other in images.Where(x=>x!=image))other.IsFeatured=false;
                }
                // A gallery photo is never promoted implicitly to the dedicated card image.
                // Repair any pre-existing duplicate featured flags without deleting media.
                var featured=images.Where(x=>x.IsFeatured).OrderBy(x=>x.Id).FirstOrDefault();
                foreach(var item in images.Where(x=>x.IsFeatured&&x!=featured))item.IsFeatured=false;
            }
            else if(entity is Data.Category cat)cat.ImageReference=remove?null:uploaded!.FileReference;
            else if(entity is Brand brand)brand.LogoReference=remove?null:uploaded!.FileReference;
            entity.ModifiedUtc=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return CatalogAdminResult.Ok(id);
        }
        catch(MediaValidationException e){return CatalogAdminResult.Reject("",e.Message);}
        catch(IOException){return CatalogAdminResult.Reject("","ذخیره فایل انجام نشد؛ فضای ذخیره‌سازی را بررسی کنید.");}
        catch(UnauthorizedAccessException){return CatalogAdminResult.Reject("","فضای ذخیره‌سازی در دسترس نیست.");}
        catch(DbUpdateException){return CatalogAdminResult.Reject("","ذخیره تصویر انجام نشد؛ صفحه را دوباره باز کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","تغییر همزمان یا خطای موقت؛ دوباره تلاش کنید.");}
    }

    public async Task<bool> IsVisibleAsync(string reference,bool administrator,CancellationToken ct)
    {
        if(!MediaStorage.IsReference(reference))return false;
        var full=reference.EndsWith("-thumb.webp",StringComparison.Ordinal)?reference[..^11]+".webp":reference;
        if(await db.ProductImages.AsNoTracking().AnyAsync(i=>(i.FileReference==reference||i.DerivativeReference==reference)&&i.IsActive&&!i.IsArchived&&
            (administrator||!i.Product.Slug.StartsWith(PaymentPilot.Prefix)&&i.Product.IsPublished&&i.Product.IsActive&&!i.Product.IsArchived&&
            i.Product.ProductCategories.Any(c=>c.Category.IsActive&&!c.Category.IsArchived)&&i.Product.Variants.Any(v=>v.IsActive&&!v.IsArchived&&v.RetailPriceIrr>0)),ct))return true;
        if(await db.Categories.AsNoTracking().AnyAsync(c=>c.ImageReference==full&&(administrator||c.IsActive&&!c.IsArchived),ct))return true;
        if(await db.Brands.AsNoTracking().AnyAsync(b=>b.LogoReference==full&&(administrator||b.IsActive&&!b.IsArchived),ct))return true;
        return await db.StoreBranding.AsNoTracking().AnyAsync(b=>b.Id==1&&b.LogoReference==full,ct);
    }
}
