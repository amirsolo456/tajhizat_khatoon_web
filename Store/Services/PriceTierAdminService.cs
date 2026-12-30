using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;
public sealed class TierInput
{
    public int MinimumQuantity{get;set;}=1;public int? MaximumQuantity{get;set;} public decimal PriceToman{get;set;}
    // datetime-local controls are explicitly labelled UTC for stable cross-host behavior.
    public DateTime? ValidFromUtc{get;set;}public DateTime? ValidToUtc{get;set;}public long Revision{get;set;}
}
public sealed record TierEditor(string ProductName,long ProductId,long VariantId,string Sku,long RetailIrr,IReadOnlyList<PriceTier> Rows,PriceTier? Selected);
public sealed class PriceTierAdminService(KhatoonDbContext db)
{
    public async Task<TierEditor?> LoadAsync(long variantId,long? editId,CancellationToken ct)
    {
        var v=await db.ProductVariants.AsNoTracking().Where(v=>v.Id==variantId&&!v.IsArchived&&!v.Product.IsArchived).Select(v=>new{v.ProductId,v.Product.PersianName,v.Sku,v.RetailPriceIrr}).SingleOrDefaultAsync(ct);if(v is null)return null;
        var rows=await db.PriceTiers.AsNoTracking().Where(x=>x.ProductVariantId==variantId).OrderBy(x=>x.MinimumQuantity).ThenBy(x=>x.Id).ToListAsync(ct);
        var selected=editId.HasValue?rows.SingleOrDefault(x=>x.Id==editId):null;if(editId.HasValue&&selected is null)return null;
        return new(v.PersianName,v.ProductId,variantId,v.Sku,v.RetailPriceIrr,rows,selected);
    }
    private static DateTime? Utc(DateTime? t)=>t.HasValue?DateTime.SpecifyKind(t.Value,DateTimeKind.Utc):null;
    private static bool Valid(PriceTier tier)=>tier.MinimumQuantity>0&&(tier.MaximumQuantity is null||tier.MaximumQuantity>=tier.MinimumQuantity)&&tier.PriceIrr>0&&(tier.ValidFromUtc is null||tier.ValidToUtc is null||tier.ValidToUtc>=tier.ValidFromUtc);
    public async Task<CatalogAdminResult> SaveAsync(long variantId,long? id,TierInput input,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var v=await db.ProductVariants.Include(v=>v.PriceTiers).SingleOrDefaultAsync(v=>v.Id==variantId&&!v.IsArchived&&!v.Product.IsArchived,ct);if(v is null)return CatalogAdminResult.Reject("","تنوع پیدا نشد یا بایگانی شده است.");
            var existing=id.HasValue?v.PriceTiers.SingleOrDefault(x=>x.Id==id):null;if(id.HasValue&&(existing is null||existing.IsArchived||existing.ModifiedUtc.Ticks!=input.Revision))return CatalogAdminResult.Reject("","پلۀ قیمت تغییر کرده یا در دسترس نیست.");
            var errors=new List<CatalogAdminError>();void Error(string f,string m)=>errors.Add(new(f,m));
            var from=Utc(input.ValidFromUtc);var to=Utc(input.ValidToUtc);long price=0;
            if(input.MinimumQuantity<1)Error(nameof(input.MinimumQuantity),"حداقل تعداد باید مثبت باشد.");
            if(input.MaximumQuantity.HasValue&&input.MaximumQuantity<input.MinimumQuantity)Error(nameof(input.MaximumQuantity),"حداکثر تعداد نمی‌تواند کمتر از حداقل باشد.");
            if(from.HasValue&&to.HasValue&&to<from)Error(nameof(input.ValidToUtc),"پایان اعتبار قبل از شروع است.");
            try{price=PricingService.PositiveIrr(input.PriceToman);}catch(ArgumentOutOfRangeException){Error(nameof(input.PriceToman),"قیمت مثبت و در محدوده ریال باشد (حداکثر یک رقم اعشار تومان).");}
            // Existing SQL unique index is per SKU and minimum, including archived rows. Reuse an old row instead of changing schema.
            if(v.PriceTiers.Any(x=>x.Id!=id&&x.MinimumQuantity==input.MinimumQuantity))Error(nameof(input.MinimumQuantity),"این حداقل تعداد قبلاً تعریف شده است؛ همان پله را ویرایش یا بازیابی کنید.");
            if((existing is null||existing.IsActive)&&v.PriceTiers.Any(x=>x.Id!=id&&x.IsActive&&!x.IsArchived&&PricingService.Overlaps(input.MinimumQuantity,input.MaximumQuantity,from,to,x)))Error(nameof(input.MinimumQuantity),"بازه تعداد و زمان با پلۀ فعال دیگری هم‌پوشانی دارد.");
            if(errors.Count>0)return new(null,errors);
            var tier=existing??new PriceTier();if(existing is null)v.PriceTiers.Add(tier);
            tier.MinimumQuantity=input.MinimumQuantity;tier.MaximumQuantity=input.MaximumQuantity;tier.PriceIrr=price;tier.ValidFromUtc=from;tier.ValidToUtc=to;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(tier.Id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. مقدار تکراری یا تغییر همزمان را بررسی کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. دوباره تلاش کنید.");}
    }
    public async Task<CatalogAdminResult> TransitionAsync(long variantId,long id,long revision,string action,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var v=await db.ProductVariants.Include(v=>v.PriceTiers).SingleOrDefaultAsync(v=>v.Id==variantId&&!v.IsArchived&&!v.Product.IsArchived,ct);var tier=v?.PriceTiers.SingleOrDefault(x=>x.Id==id);
            if(v is null||tier is null||tier.ModifiedUtc.Ticks!=revision)return CatalogAdminResult.Reject("","پلۀ قیمت تغییر کرده یا پیدا نشد.");
            switch(action)
            {
                case "activate" when !tier.IsArchived&&!tier.IsActive:
                    if(!Valid(tier)||v.PriceTiers.Any(x=>x.Id!=id&&x.IsActive&&!x.IsArchived&&PricingService.Overlaps(tier.MinimumQuantity,tier.MaximumQuantity,tier.ValidFromUtc,tier.ValidToUtc,x)))return CatalogAdminResult.Reject("","بازه یا قیمت نامعتبر یا هم‌پوشان است.");tier.IsActive=true;break;
                case "deactivate" when !tier.IsArchived&&tier.IsActive:tier.IsActive=false;break;
                case "archive" when !tier.IsArchived:tier.IsArchived=true;tier.IsActive=false;break;
                case "restore" when tier.IsArchived:tier.IsArchived=false;tier.IsActive=false;break;
                default:return CatalogAdminResult.Reject("","این عملیات در وضعیت فعلی مجاز نیست.");
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
    }
}
