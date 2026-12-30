using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed record VariantAttributeOption(long Id,string Label,bool Eligible,bool Selected);
public sealed record VariantAttributeEditor(long ProductId,string ProductName,long VariantId,long Revision,
    IReadOnlyList<AdminCatalogOption> Variants,IReadOnlyList<VariantAttributeOption> Choices);

public sealed class VariantAttributesService(KhatoonDbContext db)
{
    public async Task<VariantAttributeEditor?> LoadAsync(long productId,long? variantId,CancellationToken ct)
    {
        var product=await db.Products.AsNoTracking().Where(p=>p.Id==productId&&!p.IsArchived).Select(p=>new{p.Id,p.PersianName}).SingleOrDefaultAsync(ct);
        if(product is null)return null;
        var variants=await db.ProductVariants.AsNoTracking().Where(v=>v.ProductId==productId&&!v.IsArchived).OrderBy(v=>v.Id).Select(v=>new{v.Id,v.Sku,v.IsActive,v.ModifiedUtc}).ToListAsync(ct);
        var variant=variantId.HasValue?variants.SingleOrDefault(v=>v.Id==variantId):variants.FirstOrDefault();
        if(variant is null)return null;
        var selected=await db.VariantAttributeValues.AsNoTracking().Where(x=>x.ProductVariantId==variant.Id).Select(x=>x.AttributeValueId).ToListAsync(ct);
        var choices=await db.AttributeValues.AsNoTracking().Where(v=>(v.IsActive&&!v.IsArchived&&v.Definition.IsActive&&!v.Definition.IsArchived)||selected.Contains(v.Id))
            .OrderBy(v=>v.Definition.Name).ThenBy(v=>v.Value).Select(v=>new VariantAttributeOption(v.Id,v.Definition.Name+": "+v.Value,v.IsActive&&!v.IsArchived&&v.Definition.IsActive&&!v.Definition.IsArchived,selected.Contains(v.Id))).ToListAsync(ct);
        return new(product.Id,product.PersianName,variant.Id,variant.ModifiedUtc.Ticks,variants.Select(v=>new AdminCatalogOption(v.Id,v.Sku,v.IsActive)).ToList(),choices);
    }
    public async Task<CatalogAdminResult> SaveAsync(long productId,long variantId,long revision,IReadOnlyCollection<long> ids,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var variant=await db.ProductVariants.Include(v=>v.AttributeValues).SingleOrDefaultAsync(v=>v.Id==variantId&&v.ProductId==productId&&!v.IsArchived&&!v.Product.IsArchived,ct);
            if(variant is null||variant.ModifiedUtc.Ticks!=revision)return CatalogAdminResult.Reject("","تنوع تغییر کرده یا در دسترس نیست.");
            if(ids.Count>100||ids.Distinct().Count()!=ids.Count)return CatalogAdminResult.Reject("","مقادیر تکراری یا بیش از حد مجاز انتخاب شده‌اند.");
            var existing=variant.AttributeValues.Select(v=>v.AttributeValueId).ToHashSet();
            var values=await db.AttributeValues.AsNoTracking().Where(v=>ids.Contains(v.Id)).Select(v=>new{v.Id,v.AttributeDefinitionId,Eligible=v.IsActive&&!v.IsArchived&&v.Definition.IsActive&&!v.Definition.IsArchived}).ToListAsync(ct);
            if(values.Count!=ids.Count||values.Any(v=>!v.Eligible&&!existing.Contains(v.Id)))return CatalogAdminResult.Reject("","مقدار انتخابی معتبر و فعال نیست.");
            if(values.GroupBy(v=>v.AttributeDefinitionId).Any(g=>g.Count()>1))return CatalogAdminResult.Reject("","از هر ویژگی تنها یک مقدار انتخاب کنید.");
            foreach(var link in variant.AttributeValues.Where(x=>!ids.Contains(x.AttributeValueId)).ToList())db.VariantAttributeValues.Remove(link);
            foreach(var id in ids.Where(x=>!existing.Contains(x)))variant.AttributeValues.Add(new VariantAttributeValue{AttributeValueId=id});
            variant.ModifiedUtc=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(variantId);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. تغییر همزمان را بررسی کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. دوباره تلاش کنید.");}
    }
}
