using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class VariantInput
{
    public string? Sku{get;set;}
    public string? Model{get;set;} public string? Color{get;set;} public string? Capacity{get;set;} public string? Power{get;set;} public string? Size{get;set;}
    public decimal RetailToman{get;set;}
    public long Revision{get;set;}
}
public sealed class VariantRow
{
    public long Id{get;init;} public string Sku{get;init;}="";public string? Model{get;init;}public string? Color{get;init;}public string? Capacity{get;init;}public string? Power{get;init;}public string? Size{get;init;}
    public long RetailIrr{get;init;}public long Stock{get;init;}public long Reserved{get;init;}public bool Active{get;init;}public bool Archived{get;init;}public DateTime ModifiedUtc{get;init;}
    public VariantInput ToInput()=>new(){Sku=Sku,Model=Model,Color=Color,Capacity=Capacity,Power=Power,Size=Size,RetailToman=RetailIrr/10m,Revision=ModifiedUtc.Ticks};
    public string Status=>Archived?"archived":Active?"published":"inactive";
}
public sealed record VariantWarehouseRow(long VariantId,string Warehouse,long OnHand,long Reserved,bool Eligible);
public sealed record VariantAdminPage(string ProductName,IReadOnlyList<VariantRow> Rows,int Page,int Pages,VariantRow? Selected,IReadOnlyList<VariantWarehouseRow> Warehouses);
public sealed record PricingOption(long VariantId,long ProductId,string ProductName,string Sku,long RetailIrr,bool Active);
public sealed record PricingOptionPage(IReadOnlyList<PricingOption> Rows,int Page,int Pages);

public sealed class VariantAdminService(KhatoonDbContext db)
{
    private IQueryable<VariantRow> Rows(long productId)=>db.ProductVariants.AsNoTracking().Where(v=>v.ProductId==productId).Select(v=>new VariantRow{
        Id=v.Id,Sku=v.Sku,Model=v.Model,Color=v.Color,Capacity=v.Capacity,Power=v.Power,Size=v.Size,RetailIrr=v.RetailPriceIrr,Active=v.IsActive,Archived=v.IsArchived,ModifiedUtc=v.ModifiedUtc,
        Stock=v.InventoryBalances.Where(i=>i.IsActive&&!i.IsArchived&&i.Warehouse.IsActive&&!i.Warehouse.IsArchived).Sum(i=>(long?)(i.OnHandQuantity-i.ReservedQuantity))??0,
        Reserved=v.InventoryBalances.Where(i=>i.IsActive&&!i.IsArchived).Sum(i=>(long?)i.ReservedQuantity)??0});
    public async Task<VariantAdminPage?> LoadAsync(long productId,long? editId,string? search,int page,CancellationToken ct)
    {
        var name=await db.Products.AsNoTracking().Where(p=>p.Id==productId&&!p.IsArchived).Select(p=>p.PersianName).SingleOrDefaultAsync(ct);if(name is null)return null;
        var rows=Rows(productId);var selected=editId.HasValue?await rows.SingleOrDefaultAsync(v=>v.Id==editId,ct):null;if(editId.HasValue&&selected is null)return null;
        var term=CatalogRules.SearchText(search);if(term.Length>0)rows=rows.Where(v=>v.Sku.Contains(term)||(v.Model!=null&&v.Model.Contains(term)));
        var pages=Math.Max(1,(int)Math.Ceiling((double)await rows.CountAsync(ct)/20));page=Math.Clamp(page,1,pages);
        var items=await rows.OrderBy(v=>v.Sku).ThenBy(v=>v.Id).Skip((page-1)*20).Take(20).ToListAsync(ct);
        var ids=items.Select(v=>v.Id).ToList();var stocks=await db.InventoryBalances.AsNoTracking().Where(i=>ids.Contains(i.ProductVariantId))
            .OrderBy(i=>i.Warehouse.Name).Select(i=>new VariantWarehouseRow(i.ProductVariantId,i.Warehouse.Name,i.OnHandQuantity,i.ReservedQuantity,i.IsActive&&!i.IsArchived&&i.Warehouse.IsActive&&!i.Warehouse.IsArchived)).ToListAsync(ct);
        return new(name,items,page,pages,selected,stocks);
    }
    public async Task<PricingOptionPage> SearchPricingAsync(string? search,int page,CancellationToken ct)
    {
        var q=db.ProductVariants.AsNoTracking().Where(v=>!v.IsArchived&&!v.Product.IsArchived);var term=CatalogRules.SearchText(search);
        if(term.Length>0)q=q.Where(v=>v.Sku.Contains(term)||v.Product.PersianName.Replace("ي","ی").Replace("ك","ک").Contains(term));
        var pages=Math.Max(1,(int)Math.Ceiling((double)await q.CountAsync(ct)/20));page=Math.Clamp(page,1,pages);
        return new(await q.OrderBy(v=>v.Product.PersianName).ThenBy(v=>v.Sku).ThenBy(v=>v.Id).Skip((page-1)*20).Take(20).Select(v=>new PricingOption(v.Id,v.ProductId,v.Product.PersianName,v.Sku,v.RetailPriceIrr,v.IsActive)).ToListAsync(ct),page,pages);
    }
    private static string? Clean(string? v)=>string.IsNullOrWhiteSpace(v)?null:v.Trim();
    public Task<CatalogAdminResult> SaveAsync(long productId,long? id,VariantInput input,CancellationToken ct)
        => CatalogSku.SaveAsync(db,id is null&&string.IsNullOrWhiteSpace(input.Sku),
            ()=>SaveAttemptAsync(productId,id,input,ct),ct);

    private async Task<CatalogAdminResult> SaveAttemptAsync(long productId,long? id,VariantInput input,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(!await db.Products.AnyAsync(p=>p.Id==productId&&!p.IsArchived,ct))return CatalogAdminResult.Reject("","محصول پیدا نشد یا بایگانی شده است.");
        var v=id.HasValue?await db.ProductVariants.SingleOrDefaultAsync(x=>x.Id==id&&x.ProductId==productId,ct):null;
        if(id.HasValue&&(v is null||v.IsArchived||v.ModifiedUtc.Ticks!=input.Revision))return CatalogAdminResult.Reject("","تنوع تغییر کرده یا بایگانی شده است.");
        var errors=new List<CatalogAdminError>();void Error(string field,string message)=>errors.Add(new(field,message));
        var generatedSku=v is null&&string.IsNullOrWhiteSpace(input.Sku);
        var sku=v?.Sku??(generatedSku?CatalogSku.Generate():CatalogRules.Sku(input.Sku));
        if(v is not null&&!string.IsNullOrWhiteSpace(input.Sku)&&!string.Equals(sku,CatalogRules.Sku(input.Sku),StringComparison.Ordinal))
            Error(nameof(input.Sku),"تغییر کد کالای ثبت‌شده مجاز نیست.");
        if(!CatalogRules.IsValidSku(sku)||(input.Sku?.Length??0)>200)Error(nameof(input.Sku),"کد کالا معتبر و حداکثر ۲۰۰ نویسه وارد کنید.");
        if(v is null&&!generatedSku&&await db.ProductVariants.AnyAsync(x=>x.Sku==sku,ct))Error(nameof(input.Sku),"کد کالا قبلاً ثبت شده است.");
        foreach(var (field,value) in new[]{(nameof(input.Model),input.Model),(nameof(input.Color),input.Color),(nameof(input.Capacity),input.Capacity),(nameof(input.Power),input.Power),(nameof(input.Size),input.Size)})if(value?.Length>200)Error(field,"حداکثر ۲۰۰ نویسه وارد کنید.");
        long price=0;try{price=PricingService.PositiveIrr(input.RetailToman);}catch(ArgumentOutOfRangeException){Error(nameof(input.RetailToman),"قیمت مثبت، در محدوده مجاز و با حداکثر یک رقم اعشار باشد.");}
        if(errors.Count>0)return new(null,errors);
        if(v is null){v=new ProductVariant{ProductId=productId};db.ProductVariants.Add(v);}
        v.Sku=sku;v.Model=Clean(input.Model);v.Color=Clean(input.Color);v.Capacity=Clean(input.Capacity);v.Power=Clean(input.Power);v.Size=Clean(input.Size);v.RetailPriceIrr=price;
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(v.Id,sku);
    }
    public async Task<CatalogAdminResult> TransitionAsync(long productId,long id,long revision,string action,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var v=await db.ProductVariants.Include(x=>x.Product).SingleOrDefaultAsync(x=>x.Id==id&&x.ProductId==productId&&!x.Product.IsArchived,ct);
            if(v is null||v.ModifiedUtc.Ticks!=revision)return CatalogAdminResult.Reject("","تنوع تغییر کرده یا پیدا نشد.");
            if((action is "deactivate" or "archive")&&v.IsActive&&!v.IsArchived&&v.Product.IsPublished&&v.Product.IsActive
                &&!await db.ProductVariants.AnyAsync(x=>x.ProductId==productId&&x.Id!=id&&x.IsActive&&!x.IsArchived&&x.RetailPriceIrr>0,ct))return CatalogAdminResult.Reject("","ابتدا محصول را از انتشار خارج کنید یا تنوع فعال دیگری تعریف کنید.");
            if((action is "archive" or "deactivate")&&await db.InventoryBalances.AnyAsync(x=>x.ProductVariantId==id&&x.ReservedQuantity>0,ct))return CatalogAdminResult.Reject("","تنوع دارای موجودی رزروشده است؛ ابتدا رزروها را تعیین تکلیف کنید.");
            switch(action){case "activate" when !v.IsArchived&&!v.IsActive&&v.RetailPriceIrr>0&&CatalogRules.IsValidSku(v.Sku):v.IsActive=true;break;case "deactivate" when !v.IsArchived&&v.IsActive:v.IsActive=false;break;case "archive" when !v.IsArchived:v.IsArchived=true;v.IsActive=false;break;case "restore" when v.IsArchived:v.IsArchived=false;v.IsActive=false;break;default:return CatalogAdminResult.Reject("","این عملیات در وضعیت فعلی مجاز نیست.");}
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
    }
}
