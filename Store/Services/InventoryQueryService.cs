using Microsoft.EntityFrameworkCore;
using Store.Data;
namespace Store.Services;
public sealed record InventoryWarehouseOption(long Id,string Name,string Code,bool Active,bool Archived);
public sealed record InventoryVariantOption(long Id,string Sku,string ProductName,bool Archived);
public sealed record BalanceRow(long VariantId,long WarehouseId,string ProductName,string Sku,string Warehouse,long Physical,long Reserved,bool Eligible)
{
    public long Available=>Physical-Reserved;
}
public sealed record MovementRow(long Id,long VariantId,long WarehouseId,string ProductName,string Sku,string Warehouse,long Delta,string Kind,string? Reference,DateTime CreatedUtc);
public sealed record InventoryPage<T>(IReadOnlyList<T> Rows,int Page,int Pages);
public sealed record AdjustmentEditor(IReadOnlyList<InventoryVariantOption> Variants,IReadOnlyList<InventoryWarehouseOption> Warehouses,InventoryVariantOption? Variant,InventoryWarehouseOption? Warehouse,StockSnapshot? Stock);
public sealed class InventoryQueryService(KhatoonDbContext db)
{
    public async Task<IReadOnlyList<InventoryWarehouseOption>> WarehousesAsync(CancellationToken ct)=>await db.Warehouses.AsNoTracking().OrderBy(w=>w.Name).ThenBy(w=>w.Id).Select(w=>new InventoryWarehouseOption(w.Id,w.Name,w.Code,w.IsActive,w.IsArchived)).ToListAsync(ct);
    public async Task<InventoryPage<BalanceRow>> BalancesAsync(string? search,long? warehouseId,string? availability,int page,CancellationToken ct)
    {
        var q=db.InventoryBalances.AsNoTracking();var term=CatalogRules.SearchText(search);
        if(term.Length>0)q=q.Where(x=>x.Variant.Sku.Contains(term)||x.Variant.Product.PersianName.Replace("ي","ی").Replace("ك","ک").Contains(term));
        if(warehouseId.HasValue)q=q.Where(x=>x.WarehouseId==warehouseId);
        if(availability=="in-stock")q=q.Where(x=>x.IsActive&&!x.IsArchived&&x.Warehouse.IsActive&&!x.Warehouse.IsArchived&&x.Variant.IsActive&&!x.Variant.IsArchived&&x.Variant.Product.IsActive&&!x.Variant.Product.IsArchived&&x.OnHandQuantity>x.ReservedQuantity);
        if(availability=="reserved")q=q.Where(x=>x.ReservedQuantity>0);
        if(availability=="out-of-stock")q=q.Where(x=>!x.IsActive||x.IsArchived||!x.Warehouse.IsActive||x.Warehouse.IsArchived||!x.Variant.IsActive||x.Variant.IsArchived||!x.Variant.Product.IsActive||x.Variant.Product.IsArchived||x.OnHandQuantity<=x.ReservedQuantity);
        var pages=Math.Max(1,(int)Math.Ceiling((double)await q.CountAsync(ct)/20));page=Math.Clamp(page,1,pages);
        return new(await q.OrderBy(x=>x.Variant.Sku).ThenBy(x=>x.Warehouse.Name).ThenBy(x=>x.ProductVariantId).ThenBy(x=>x.WarehouseId).Skip((page-1)*20).Take(20)
            .Select(x=>new BalanceRow(x.ProductVariantId,x.WarehouseId,x.Variant.Product.PersianName,x.Variant.Sku,x.Warehouse.Name,x.OnHandQuantity,x.ReservedQuantity,x.IsActive&&!x.IsArchived&&x.Warehouse.IsActive&&!x.Warehouse.IsArchived&&x.Variant.IsActive&&!x.Variant.IsArchived&&x.Variant.Product.IsActive&&!x.Variant.Product.IsArchived)).ToListAsync(ct),page,pages);
    }
    public async Task<InventoryPage<MovementRow>> MovementsAsync(string? search,long? warehouseId,string? kind,int page,CancellationToken ct)
    {
        var q=db.InventoryTransactions.AsNoTracking();var term=CatalogRules.SearchText(search);
        if(term.Length>0)q=q.Where(x=>x.Variant.Sku.Contains(term)||x.Variant.Product.PersianName.Replace("ي","ی").Replace("ك","ک").Contains(term));
        if(warehouseId.HasValue)q=q.Where(x=>x.WarehouseId==warehouseId);
        if(kind is "Intake" or "Reduction" or "Adjustment" or "OrderSale")q=q.Where(x=>x.TransactionType==kind);
        var pages=Math.Max(1,(int)Math.Ceiling((double)await q.CountAsync(ct)/20));page=Math.Clamp(page,1,pages);
        return new(await q.OrderByDescending(x=>x.CreatedUtc).ThenByDescending(x=>x.Id).Skip((page-1)*20).Take(20)
            .Select(x=>new MovementRow(x.Id,x.ProductVariantId,x.WarehouseId,x.Variant.Product.PersianName,x.Variant.Sku,x.Warehouse.Name,x.QuantityDelta,x.TransactionType,x.Reference,x.CreatedUtc)).ToListAsync(ct),page,pages);
    }
    public async Task<AdjustmentEditor?> EditorAsync(string? search,long? variantId,long? warehouseId,CancellationToken ct)
    {
        var baseQuery=db.ProductVariants.AsNoTracking();var term=CatalogRules.SearchText(search);
        var q=baseQuery;if(term.Length>0)q=q.Where(x=>x.Sku.Contains(term)||x.Product.PersianName.Replace("ي","ی").Replace("ك","ک").Contains(term));
        var variants=await q.OrderBy(x=>x.Sku).ThenBy(x=>x.Id).Take(30).Select(x=>new InventoryVariantOption(x.Id,x.Sku,x.Product.PersianName,x.IsArchived||x.Product.IsArchived)).ToListAsync(ct);
        InventoryVariantOption? variant=null;
        if(variantId.HasValue){variant=variants.SingleOrDefault(x=>x.Id==variantId)??await baseQuery.Where(x=>x.Id==variantId).Select(x=>new InventoryVariantOption(x.Id,x.Sku,x.Product.PersianName,x.IsArchived||x.Product.IsArchived)).SingleOrDefaultAsync(ct);if(variant is null)return null;if(!variants.Any(x=>x.Id==variant.Id))variants.Insert(0,variant);}
        var warehouses=await WarehousesAsync(ct);var warehouse=warehouses.SingleOrDefault(x=>x.Id==warehouseId);if(warehouseId.HasValue&&warehouse is null)return null;
        StockSnapshot? stock=null;
        if(variant is not null&&warehouse is not null)
        {
            var balance=await db.InventoryBalances.AsNoTracking().Include(x=>x.Variant).ThenInclude(x=>x.Product).SingleOrDefaultAsync(x=>x.ProductVariantId==variant.Id&&x.WarehouseId==warehouse.Id,ct);
            stock=balance is null?new(0,0,null,false):new(balance.OnHandQuantity,balance.ReservedQuantity,Convert.ToBase64String(balance.RowVersion),balance.IsActive&&!balance.IsArchived&&warehouse.Active&&!warehouse.Archived&&balance.Variant.IsActive&&!balance.Variant.IsArchived&&balance.Variant.Product.IsActive&&!balance.Variant.Product.IsArchived);
        }
        return new(variants,warehouses,variant,warehouse,stock);
    }
}
