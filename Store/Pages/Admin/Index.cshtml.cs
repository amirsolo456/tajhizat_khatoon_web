using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Pages.Admin;
public sealed class IndexModel(KhatoonDbContext db) : PageModel
{
    public int TotalProducts { get; private set; } public int PublishedProducts { get; private set; } public int DraftProducts { get; private set; } public int Categories { get; private set; } public int Brands { get; private set; } public int Variants { get; private set; } public int LowStock { get; private set; } public int OutOfStock { get; private set; }
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        TotalProducts = await db.Products.CountAsync(x => !x.IsArchived, cancellationToken); PublishedProducts = await db.Products.CountAsync(x => x.IsPublished && x.IsActive && !x.IsArchived, cancellationToken); DraftProducts = TotalProducts - PublishedProducts; Categories = await db.Categories.CountAsync(x => !x.IsArchived, cancellationToken); Brands = await db.Brands.CountAsync(x => !x.IsArchived, cancellationToken); Variants = await db.ProductVariants.CountAsync(x => x.IsActive && !x.IsArchived, cancellationToken);
        var stock = db.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && !v.IsArchived && v.Product.IsActive && !v.Product.IsArchived)
            .Select(v => new
            {
                Quantity = v.InventoryBalances.Where(i => i.IsActive && !i.IsArchived
                    && i.Warehouse.IsActive && !i.Warehouse.IsArchived)
                    .Sum(i => (long?)(i.OnHandQuantity - i.ReservedQuantity)) ?? 0
            });
        LowStock = await stock.CountAsync(x => x.Quantity > 0 && x.Quantity <= 3, cancellationToken);
        OutOfStock = await stock.CountAsync(x => x.Quantity <= 0, cancellationToken);
    }
}
