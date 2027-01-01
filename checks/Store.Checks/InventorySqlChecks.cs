using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

internal static class InventorySqlChecks
{
    public static async Task RunAsync()
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        var options=new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options;
        long variantId,warehouseId;string revision;long originalCount;
        // Explicit fixture-only reservation; production order reservation is not implemented.
        await using(var db=new KhatoonDbContext(options))
        {
            variantId=await db.ProductVariants.Where(v=>v.Sku=="CI-D-SKU").Select(v=>v.Id).SingleAsync();
            warehouseId=await db.Warehouses.Where(w=>w.Code=="CI-D-WH").Select(w=>w.Id).SingleAsync();
            var balance=await db.InventoryBalances.SingleAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId);
            Check(balance.OnHandQuantity==7,"HTTP fixture balance");balance.ReservedQuantity=4;await db.SaveChangesAsync();revision=Convert.ToBase64String(balance.RowVersion);
            originalCount=await db.InventoryTransactions.CountAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId);
        }
        async Task<InventoryResult> Apply(InventoryAdjustment input){await using var db=new KhatoonDbContext(options);return await new InventoryService(db).ApplyAsync(variantId,warehouseId,input,"ci-fixture");}
        var blocked=new InventoryAdjustment{OperationId=Guid.NewGuid(),ExpectedVersion=revision,Kind="Reduction",Quantity=4,Reason="would break reservation"};
        Check(!(await Apply(blocked)).Succeeded,"reserved protection");
        await using(var db=new KhatoonDbContext(options))
        {var balance=await db.InventoryBalances.AsNoTracking().SingleAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId);Check(balance.OnHandQuantity==7&&balance.ReservedQuantity==4,"rejected movement leaves balance intact");Check(await db.InventoryTransactions.CountAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId)==originalCount,"rejected movement adds no history");}
        var valid=new InventoryAdjustment{OperationId=Guid.NewGuid(),ExpectedVersion=revision,Kind="Reduction",Quantity=3,Reason="allowed reserved fixture"};
        var receipt=await Apply(valid);Check(receipt.Succeeded&&receipt.MovementId.HasValue,"valid movement committed");
        Check((await Apply(valid)).Duplicate,"same receipt is duplicate no-op");
        Check(!(await Apply(new(){OperationId=Guid.NewGuid(),ExpectedVersion=revision,Kind="Intake",Quantity=1,Reason="stale"})).Succeeded,"stale revision rejected");
        await using(var db=new KhatoonDbContext(options))
        {
            var balance=await db.InventoryBalances.AsNoTracking().SingleAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId);
            Check(balance.OnHandQuantity==4&&balance.ReservedQuantity==4&&!balance.RowVersion.SequenceEqual(Convert.FromBase64String(revision)),"rowversion and physical/reserved updated atomically");
            Check(await db.InventoryTransactions.CountAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId)==originalCount+1,"exactly one movement committed");
            var movement=await db.InventoryTransactions.SingleAsync(x=>x.Id==receipt.MovementId);Check(movement.QuantityDelta==-3,"movement delta matches balance");
            movement.Reference="attempted edit";try{await db.SaveChangesAsync();throw new Exception("history edit unexpectedly allowed");}catch(InvalidOperationException){ }
        }
        await using(var db=new KhatoonDbContext(options))
        {var movement=await db.InventoryTransactions.SingleAsync(x=>x.Id==receipt.MovementId);Check(InventoryService.MovementReason(movement.Reference)=="allowed reserved fixture","immutable history update rejected");db.InventoryTransactions.Remove(movement);try{await db.SaveChangesAsync();throw new Exception("history delete unexpectedly allowed");}catch(InvalidOperationException){ }}
        await using(var db=new KhatoonDbContext(options)){Check(await db.InventoryTransactions.AnyAsync(x=>x.Id==receipt.MovementId),"immutable history deletion rejected");}
        // The new downstream real-browser tier discovery fixture uses this
        // same CI-D SKU. Its four-unit hold was synthetic (not an order).
        // Complete the reservation-protection checks above first, then release
        // only that test hold and restore physical stock through the real ledger.
        string restoreRevision;
        await using(var db=new KhatoonDbContext(options))
        {
            var balance=await db.InventoryBalances.SingleAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId);
            Check(balance.OnHandQuantity==4&&balance.ReservedQuantity==4,"only expected synthetic stock and hold restored");
            balance.ReservedQuantity=0;await db.SaveChangesAsync();
            restoreRevision=Convert.ToBase64String(balance.RowVersion);
        }
        var restored=await Apply(new(){OperationId=Guid.NewGuid(),ExpectedVersion=restoreRevision,Kind="Intake",Quantity=3,Reason="restore disposable tier browser fixture"});
        Check(restored.Succeeded&&restored.MovementId.HasValue,"browser fixture stock restored with real stock ledger");
        await using(var db=new KhatoonDbContext(options))
        {
            var balance=await db.InventoryBalances.AsNoTracking().SingleAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId);
            Check(balance.OnHandQuantity==7&&balance.ReservedQuantity==0,"tier browser fixture available seven units after isolated stock tests");
            Check(await db.InventoryTransactions.CountAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId)==originalCount+2,"fixture restoration records its own intake without modifying tested history");
        }
        Console.WriteLine("PASS: SQL Server reserved stock, rowversion, atomic ledger and immutable history");
    }
    private static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);Console.WriteLine("PASS: "+message);}
}
