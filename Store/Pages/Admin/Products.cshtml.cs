using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Pages.Admin;
public sealed class ProductsModel(KhatoonDbContext db) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Query { get; set; } [BindProperty(SupportsGet = true)] public bool? Published { get; set; } [BindProperty(SupportsGet = true)] public int Page { get; set; } = 1; public IReadOnlyList<Row> Items { get; private set; } = [];
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        if (Page < 1) Page = 1; var q = db.Products.AsNoTracking().Where(x => !x.IsArchived).Include(x => x.Variants).AsQueryable(); if (!string.IsNullOrWhiteSpace(Query)) q = q.Where(x => x.PersianName.Contains(Query) || x.Variants.Any(v => v.Sku.Contains(Query))); if (Published.HasValue) q = q.Where(x => x.IsPublished == Published.Value); Items = await q.OrderBy(x => x.PersianName).Skip((Page - 1) * 20).Take(20).Select(x => new Row(x.Id, x.PersianName, x.Variants.OrderBy(v => v.Id).Select(v => v.Sku).FirstOrDefault() ?? "-", x.Variants.OrderBy(v => v.Id).Select(v => v.RetailPriceIrr).FirstOrDefault(), x.Variants.SelectMany(v => v.InventoryBalances).Sum(i => i.OnHandQuantity - i.ReservedQuantity), x.IsPublished)).ToListAsync(cancellationToken);
    }
    public record Row(long Id, string Name, string Sku, long PriceIrr, long Stock, bool Published);
}
