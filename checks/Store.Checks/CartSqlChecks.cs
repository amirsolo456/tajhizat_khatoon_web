using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

internal static class CartSqlChecks
{
    internal static async Task RunAsync(string mode)
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        await using var db=new KhatoonDbContext(new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options);
        switch(mode)
        {
            case "prepare":
                // Only synthetic 006-C fixtures: two in-stock variants with different SKU/price.
                var warehouse=await db.Warehouses.Where(w=>w.Code=="DEFAULT").Select(w=>w.Id).SingleAsync();
                foreach(var sku in new[]{"CI-C-NEW","CI-C-ROOT"})
                {
                    var id=await db.ProductVariants.Where(v=>v.Sku==sku).Select(v=>v.Id).SingleAsync();
                    if(!await db.InventoryBalances.AnyAsync(v=>v.ProductVariantId==id&&v.WarehouseId==warehouse))
                        db.InventoryBalances.Add(new InventoryBalance{ProductVariantId=id,WarehouseId=warehouse,OnHandQuantity=sku=="CI-C-NEW"?5:2,ReservedQuantity=0});
                }
                await db.SaveChangesAsync();break;
            case "snapshot":
                var balances=await db.InventoryBalances.AsNoTracking().OrderBy(i=>i.ProductVariantId).ThenBy(i=>i.WarehouseId)
                    .Select(i=>new{i.ProductVariantId,i.WarehouseId,i.OnHandQuantity,i.ReservedQuantity,i.RowVersion}).ToListAsync();
                var moves=await db.InventoryTransactions.AsNoTracking().OrderBy(i=>i.Id).Select(i=>new{i.Id,i.ProductVariantId,i.WarehouseId,i.QuantityDelta,i.TransactionType,i.Reference}).ToListAsync();
                Console.WriteLine("CART-STOCK:"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{balances,moves})))));break;
            case "resend":
                var otp=await db.CustomerOtps.SingleAsync(x=>x.Phone=="+989120000011");otp.LastSentUtc=DateTime.UtcNow.AddSeconds(-61);await db.SaveChangesAsync();break;
            case "expire":
                var guest=await db.Carts.SingleAsync(c=>c.CustomerId==null&&c.Status==CartStatus.Active&&c.Items.Any(i=>i.Variant.Sku=="KH-109"));
                guest.ExpiresUtc=DateTime.UtcNow.AddSeconds(-1);await db.SaveChangesAsync();break;
            case "disable": case "enable":
                await db.Products.Where(p=>p.Slug=="heater-fan").ExecuteUpdateAsync(s=>s.SetProperty(p=>p.IsPublished,mode=="enable"));break;
            case "minimum-injector-6": case "minimum-injector-restore":
                await db.Products.Where(p=>p.Slug=="injector-5").ExecuteUpdateAsync(s=>s.SetProperty(p=>p.MinimumOrderQuantity,mode=="minimum-injector-6"?6:1));break;
            case "minimum-2": case "minimum-3": case "minimum-restore":
                await db.Products.Where(p=>p.Slug=="ci-c-test").ExecuteUpdateAsync(s=>s.SetProperty(p=>p.MinimumOrderQuantity,mode=="minimum-2"?2:mode=="minimum-3"?3:1));break;
            case "tail-cart-on": case "tail-cart-off":
                // Temporarily leave 2..4 as the final effective tier on the
                // known stocked fixture. Re-enable its 5 and 10 tiers afterwards.
                var tailRows=await db.PriceTiers.Where(t=>t.Variant.Sku=="CI-C-NEW"&&(t.MinimumQuantity==5||t.MinimumQuantity==10)).ToListAsync();
                if(tailRows.Count!=2)throw new InvalidOperationException("Expected actual fixture ranges");
                foreach(var row in tailRows)row.IsActive=mode=="tail-cart-off";
                await db.SaveChangesAsync();
                if(await db.PriceTiers.CountAsync(t=>t.Variant.Sku=="CI-C-NEW"&&(t.MinimumQuantity==5||t.MinimumQuantity==10)&&t.IsActive)!=(mode=="tail-cart-off"?2:0))throw new InvalidOperationException("Tail fixture mutation not persisted");
                Console.WriteLine("TAIL-CART-FIXTURE:"+mode);break;
            case "price-850": case "price-875": case "price-premium": case "price-expired": case "price-restore":
                // Only the disposable synthetic tier set up by 006-C; no inventory mutation.
                var tier=await db.PriceTiers.SingleAsync(t=>t.Variant.Sku=="CI-C-NEW"&&t.MinimumQuantity==2);
                tier.PriceIrr=mode switch{"price-850"=>850,"price-875"=>875,"price-premium"=>1200,_=>900};
                tier.ValidToUtc=mode=="price-expired"?DateTime.UtcNow.AddSeconds(-1):null;
                await db.SaveChangesAsync();break;
            case "address-legacy":
                // Mimic an existing old free-text address, not a new permitted
                // destination; use only the authenticated synthetic fixture.
                var legacyAddress=await db.CustomerAddresses.SingleAsync(a=>a.Customer.Phone=="+989120000011"&&a.Title=="CI-HOME");
                legacyAddress.Province="Legacy Zanjan";
                legacyAddress.City="Legacy Village";
                await db.SaveChangesAsync();
                Console.WriteLine("ADDRESS-LEGACY-FIXTURE");break;
            case "check":
                var carts=await db.Carts.AsNoTracking().Where(c=>c.GuestTokenHash!=null).ToListAsync();
                if(carts.Count==0||carts.Any(c=>c.GuestTokenHash is not {Length:64}||!c.GuestTokenHash.All(Uri.IsHexDigit)))throw new InvalidOperationException("Guest token is not a fixed-size hash");
                if(await db.CartItems.AnyAsync(i=>i.Quantity<=0))throw new InvalidOperationException("Invalid cart quantity");
                var owner=await db.Customers.SingleAsync(c=>c.Phone=="+989120000011");
                if(await db.Carts.CountAsync(c=>c.CustomerId==owner.Id&&c.Status==CartStatus.Active)!=1||!await db.Carts.AnyAsync(c=>c.Status==CartStatus.Merged&&c.GuestTokenHash!=null))throw new InvalidOperationException("Expected exactly one active customer cart and retained merged guest");
                async Task Reject(Func<Task> insert,params int[] expected)
                {
                    try{await insert();throw new InvalidOperationException("Database accepted invalid cart row");}catch(SqlException e)when(expected.Contains(e.Number)){}
                }
                await Reject(()=>db.Database.ExecuteSqlRawAsync("INSERT dbo.Carts(CustomerId,GuestTokenHash,Status,CreatedUtc,ModifiedUtc,ExpiresUtc) VALUES(NULL,NULL,1,SYSUTCDATETIME(),SYSUTCDATETIME(),NULL);"),547);
                await Reject(()=>db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.Carts(CustomerId,Status,CreatedUtc,ModifiedUtc) VALUES({owner.Id},1,SYSUTCDATETIME(),SYSUTCDATETIME());"),2601,2627);
                var cart=await db.Carts.SingleAsync(c=>c.CustomerId==owner.Id&&c.Status==CartStatus.Active);
                var unused=await db.ProductVariants.Where(v=>v.Sku=="KH-108").Select(v=>v.Id).SingleAsync();
                await Reject(()=>db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.CartItems(CartId,ProductVariantId,Quantity,CreatedUtc,ModifiedUtc) VALUES({cart.Id},{unused},0,SYSUTCDATETIME(),SYSUTCDATETIME());"),547);
                await Reject(()=>db.Database.ExecuteSqlRawAsync("UPDATE dbo.Products SET MinimumOrderQuantity=0 WHERE Slug='ci-c-test';"),547);
                Console.WriteLine("PASS: cart owner/quantity constraints, active uniqueness, guest hash and merged source");break;
            default: throw new InvalidOperationException("Unknown cart check");
        }
    }
}
