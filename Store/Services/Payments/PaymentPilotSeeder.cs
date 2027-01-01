using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

// Explicit local operator command, never a web endpoint or automatic seed.
// Creates a segregated stock balance, one hidden product and test pickup method.
internal static class PaymentPilotSeeder
{
    internal static bool AllowedContext(KhatoonDbContext db,IWebHostEnvironment environment)
    {
        try
        {
            var c=new SqlConnectionStringBuilder(db.Database.GetConnectionString()??"");
            if(c.AttachDBFilename.Length!=0||!c.IntegratedSecurity)return false;
            if(environment.IsProduction())
                return c.InitialCatalog=="KhatoonEquipmentDb"&&
                    c.DataSource is @"lpc:.\SQLEXPRESS" or @".\SQLEXPRESS" or @"(local)\SQLEXPRESS";
            return environment.IsDevelopment()&&c.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)&&
                (c.InitialCatalog.StartsWith("KhatoonEquipmentDb_Upgrade_",StringComparison.Ordinal)||
                 c.InitialCatalog.StartsWith("KhatoonPayableChecks_",StringComparison.Ordinal));
        }
        catch(ArgumentException){return false;}
    }
    internal static async Task<PaymentPilot> PrepareAsync(KhatoonDbContext db,IWebHostEnvironment environment,long customerId,long adminId,long categoryId,CancellationToken ct)
    {
        if(!AllowedContext(db,environment)||(await db.Database.GetPendingMigrationsAsync(ct)).Any())
            throw new InvalidOperationException("Reviewed local server or isolated rehearsal database required.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(customerId<=0||adminId<=0||categoryId<=0||!await db.Customers.AnyAsync(x=>x.Id==customerId&&x.IsActive,ct)||
           !await db.UserRoles.AnyAsync(x=>x.UserId==adminId&&db.Roles.Any(r=>r.Id==x.RoleId&&r.NormalizedName=="ADMINISTRATOR"),ct)||
           !await db.Categories.AnyAsync(x=>x.Id==categoryId&&x.IsActive&&!x.IsArchived,ct))
            throw new InvalidOperationException("Select the approved active test customer, administrator and existing category.");
        if(await db.Products.AnyAsync(x=>x.Slug.StartsWith(PaymentPilot.Prefix)&&!x.IsArchived,ct))
            throw new InvalidOperationException("A test product already exists; inspect it rather than replenishing automatically.");
        var suffix=Guid.NewGuid().ToString("N");
        var now=DateTime.UtcNow;
        var product=new Store.Data.Product{PersianName="محصول آزمایشی پرداخت خاتون",Slug=PaymentPilot.Prefix+suffix,IsPublished=true,
            ShortDescription="صرفاً آزمون کنترل‌شده مالک فروشگاه؛ کالای فروشی عمومی نیست."};
        var warehouse=new Warehouse{Name="موجودی جداگانه تست پرداخت",Code="PAYMENTTEST-"+suffix[..12]};
        var method=new DeliveryMethod{Name=PaymentPilot.DeliveryPrefix+suffix[..12],Kind=DeliveryMethodKind.Pickup,
            FeeIrr=0,ZeroFeeConfirmed=true,IsEnabled=true,Nationwide=true,Instructions="صرفاً تست پرداخت مالک؛ تحویل کالای واقعی ندارد.",
            ModifiedByAdminId=adminId};
        db.AddRange(product,warehouse,method);await db.SaveChangesAsync(ct);
        db.ProductCategories.Add(new ProductCategory{ProductId=product.Id,CategoryId=categoryId});
        var variant=new ProductVariant{ProductId=product.Id,Sku="PAYMENTTEST-"+suffix,RetailPriceIrr=PaymentPilot.UnitIrr};
        db.Add(variant);await db.SaveChangesAsync(ct);
        db.InventoryBalances.Add(new InventoryBalance{ProductVariantId=variant.Id,WarehouseId=warehouse.Id,OnHandQuantity=PaymentPilot.MaximumQuantity});
        db.InventoryTransactions.Add(new InventoryTransaction{ProductVariantId=variant.Id,WarehouseId=warehouse.Id,QuantityDelta=PaymentPilot.MaximumQuantity,
            TransactionType="Intake",Reference="PaymentPilot|"+suffix,CreatedUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return new(customerId,variant.Id,product.Slug,method.Id);
    }
}
