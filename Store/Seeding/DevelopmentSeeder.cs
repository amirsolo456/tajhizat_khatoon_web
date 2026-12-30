using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Seeding;

public static class DevelopmentSeeder
{
    public static async Task SeedAsync(KhatoonDbContext db, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var names = new[] { ("syringes", "سرنگ و تجهیزات تزریق"), ("shears", "پشم‌چین و لوازم جانبی"), ("lamps", "لامپ حرارتی مادون قرمز"), ("waterers", "آبخوری اتوماتیک دام"), ("hooves", "سم‌چین و ابزار اصلاح سم"), ("flooring", "کف‌پوش دامداری"), ("tags", "پلاک و شناسایی دام"), ("heaters", "هیتر و تجهیزات گرمایشی"), ("parts", "قطعات یدکی") };
        foreach (var (slug, name) in names) if (!await db.Categories.AnyAsync(x => x.Slug == slug, cancellationToken)) db.Categories.Add(new Store.Data.Category { Slug = slug, DisplayName = name, SortOrder = Array.IndexOf(names, (slug, name)) });
        if (!await db.Warehouses.AnyAsync(x => x.Code == "DEFAULT", cancellationToken)) db.Warehouses.Add(new Store.Data.Warehouse { Code = "DEFAULT", Name = "انبار پیش‌فرض توسعه" });
        await db.SaveChangesAsync(cancellationToken);
        var warehouse = await db.Warehouses.SingleAsync(x => x.Code == "DEFAULT", cancellationToken);
        var examples = new[] { ("injector-5", "سرنگ اتوماتیک ۵ میلی‌لیتری", "KH-101", "syringes", 12500000L), ("shears-500", "پشم‌چین برقی ۵۰۰ وات", "KH-102", "shears", 48500000L), ("lamp-250", "لامپ حرارتی ۲۵۰ وات", "KH-103", "lamps", 3650000L), ("waterer-steel", "آبخوری اتوماتیک استیل", "KH-104", "waterers", 18900000L), ("hoof-clip", "قیچی سم‌چین دستی", "KH-105", "hooves", 7500000L), ("mat-20", "کف‌پوش لاستیکی ۲۰ میلی‌متری", "KH-106", "flooring", 9800000L), ("collar-yellow", "قلاده شماره‌دار زرد", "KH-107", "tags", 1750000L), ("heater-fan", "هیتر صنعتی فن‌دار", "KH-108", "heaters", 92000000L), ("blade-13", "تیغه پشم‌چین ۱۳ دندانه", "KH-109", "parts", 6700000L) };
        foreach (var e in examples)
        {
            if (await db.Products.AnyAsync(x => x.Slug == e.Item1, cancellationToken)) continue;
            var category = await db.Categories.SingleAsync(x => x.Slug == e.Item4, cancellationToken);
            var product = new Store.Data.Product { Slug = e.Item1, PersianName = e.Item2, FullDescription = "اطلاعات و قیمت این مورد نمونه و صرفاً برای محیط توسعه است.", IsPublished = true };
            product.ProductCategories.Add(new Store.Data.ProductCategory { CategoryId = category.Id });
            product.Variants.Add(new Store.Data.ProductVariant { Sku = e.Item3, RetailPriceIrr = e.Item5, IsActive = true });
            db.Products.Add(product); await db.SaveChangesAsync(cancellationToken);
            db.InventoryBalances.Add(new Store.Data.InventoryBalance { ProductVariantId = product.Variants.Single().Id, WarehouseId = warehouse.Id, OnHandQuantity = 10, ReservedQuantity = 0 });
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}