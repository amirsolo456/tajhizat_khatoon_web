using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

namespace Store.Pages.Admin;

public sealed class ProductsModel(KhatoonDbContext db) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "q")] public string? Query { get; set; }
    [BindProperty(SupportsGet = true)] public bool? Published { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public IReadOnlyList<Row> Items { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        const int pageSize = 20;
        Query = CatalogRules.SearchText(Query);
        var q = db.Products.AsNoTracking().Where(x => !x.IsArchived);
        if (!string.IsNullOrWhiteSpace(Query))
        {
            var persianTerm = CatalogRules.PersianDigits(Query);
            var arabicTerm = CatalogRules.ArabicDigits(Query);
            q = q.Where(x => x.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(Query)
                || x.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(persianTerm)
                || x.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(arabicTerm)
                || x.Variants.Any(v => v.Sku.Contains(Query)));
        }
        if (Published.HasValue) q = q.Where(x => (x.IsPublished && x.IsActive) == Published.Value);
        TotalPages = Math.Max(1, (int)Math.Ceiling((double)await q.CountAsync(cancellationToken) / pageSize));
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Items = await q.OrderBy(x => x.PersianName).ThenBy(x => x.Id).Skip((PageNumber - 1) * pageSize).Take(pageSize)
            .Select(x => new Row(x.Id, x.PersianName,
                x.Variants.Where(v => v.IsActive && !v.IsArchived).OrderBy(v => v.RetailPriceIrr).ThenBy(v => v.Id).Select(v => v.Sku).FirstOrDefault() ?? "-",
                x.Variants.Where(v => v.IsActive && !v.IsArchived).OrderBy(v => v.RetailPriceIrr).ThenBy(v => v.Id).Select(v => (long?)v.RetailPriceIrr).FirstOrDefault(),
                x.Variants.Where(v => v.IsActive && !v.IsArchived).SelectMany(v => v.InventoryBalances)
                    .Where(i => i.IsActive && !i.IsArchived && i.Warehouse.IsActive && !i.Warehouse.IsArchived)
                    .Sum(i => (long?)(i.OnHandQuantity - i.ReservedQuantity)) ?? 0,
                x.IsPublished && x.IsActive)).ToListAsync(cancellationToken);
    }

    public record Row(long Id, string Name, string Sku, long? PriceIrr, long Stock, bool Published);
}
