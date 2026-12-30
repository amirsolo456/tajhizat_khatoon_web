using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
namespace Store.Services;
public sealed class WarehouseInput{public string Name{get;set;}="";public string Code{get;set;}="";public long Revision{get;set;}}
public sealed record WarehouseRow(long Id,string Name,string Code,bool Active,bool Archived,DateTime ModifiedUtc);
public sealed record WarehousePage(IReadOnlyList<WarehouseRow> Rows,int Page,int Pages,WarehouseRow? Selected);
public sealed class WarehouseAdminService(KhatoonDbContext db)
{
    public async Task<WarehousePage?> LoadAsync(long? editId,string? search,int page,CancellationToken ct)
    {
        var q=db.Warehouses.AsNoTracking();var term=CatalogRules.SearchText(search);
        var selected=editId.HasValue?await q.Where(x=>x.Id==editId).Select(x=>new WarehouseRow(x.Id,x.Name,x.Code,x.IsActive,x.IsArchived,x.ModifiedUtc)).SingleOrDefaultAsync(ct):null;
        if(editId.HasValue&&selected is null)return null;
        if(term.Length>0)q=q.Where(x=>x.Code.Contains(term)||x.Name.Replace("ي","ی").Replace("ك","ک").Contains(term));
        var pages=Math.Max(1,(int)Math.Ceiling((double)await q.CountAsync(ct)/20));page=Math.Clamp(page,1,pages);
        return new(await q.OrderBy(x=>x.Name).ThenBy(x=>x.Id).Skip((page-1)*20).Take(20).Select(x=>new WarehouseRow(x.Id,x.Name,x.Code,x.IsActive,x.IsArchived,x.ModifiedUtc)).ToListAsync(ct),page,pages,selected);
    }
    public async Task<CatalogAdminResult> SaveAsync(long? id,WarehouseInput input,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var w=id.HasValue?await db.Warehouses.SingleOrDefaultAsync(x=>x.Id==id,ct):null;
            if(id.HasValue&&(w is null||w.IsArchived||w.ModifiedUtc.Ticks!=input.Revision))return CatalogAdminResult.Reject("","انبار تغییر کرده یا بایگانی شده است.");
            var name=input.Name?.Trim();var code=CatalogRules.Sku(input.Code);
            if(string.IsNullOrWhiteSpace(name)||name.Length>200)return CatalogAdminResult.Reject(nameof(input.Name),"نام انبار ضروری و حداکثر ۲۰۰ نویسه است.");
            if(!CatalogRules.IsValidSku(code)||(input.Code?.Length??0)>200)return CatalogAdminResult.Reject(nameof(input.Code),"کد انبار نامعتبر است.");
            if(await db.Warehouses.AnyAsync(x=>x.Code==code&&x.Id!=id,ct))return CatalogAdminResult.Reject(nameof(input.Code),"کد انبار قبلاً ثبت شده است.");
            if(w is null){w=new Warehouse();db.Warehouses.Add(w);}w.Name=name;w.Code=code;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(w.Id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","ذخیره انجام نشد؛ کد تکراری یا تغییر همزمان را بررسی کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. دوباره تلاش کنید.");}
    }
    public async Task<CatalogAdminResult> TransitionAsync(long id,long revision,string action,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var w=await db.Warehouses.SingleOrDefaultAsync(x=>x.Id==id,ct);
            if(w is null||w.ModifiedUtc.Ticks!=revision)return CatalogAdminResult.Reject("","انبار پیدا نشد یا تغییر کرده است.");
            if((action is "deactivate" or "archive")&&await db.InventoryBalances.AnyAsync(x=>x.WarehouseId==id&&(x.OnHandQuantity>0||x.ReservedQuantity>0),ct))return CatalogAdminResult.Reject("","انبار دارای موجودی است. ابتدا موجودی و رزروها را تعیین تکلیف کنید.");
            switch(action){case "activate" when !w.IsArchived&&!w.IsActive:w.IsActive=true;break;case "deactivate" when !w.IsArchived&&w.IsActive:w.IsActive=false;break;case "archive" when !w.IsArchived:w.IsArchived=true;w.IsActive=false;break;case "restore" when w.IsArchived:w.IsArchived=false;w.IsActive=false;break;default:return CatalogAdminResult.Reject("","این عملیات در وضعیت فعلی مجاز نیست.");}
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
    }
}
