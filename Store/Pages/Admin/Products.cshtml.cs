using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

namespace Store.Pages.Admin;

public sealed class ProductsModel(KhatoonDbContext db, CatalogAdminService admin) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "q")] public string? Query { get; set; }
    [BindProperty(SupportsGet = true)] public bool? Published { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public long? CategoryId { get; set; }
    [BindProperty(SupportsGet = true)] public string? Availability { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;
    [TempData] public string? Notice { get; set; }
    [TempData] public string? Error { get; set; }
    public int TotalPages { get; private set; } = 1;
    public IReadOnlyList<Row> Items { get; private set; } = [];
    public IReadOnlyList<AdminCatalogOption> Categories { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        const int pageSize = 20;
        Query = CatalogRules.SearchText(Query);
        Categories = await admin.CategoriesAsync(cancellationToken);
        var q = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(Query))
        {
            var term = Query; var persianTerm = CatalogRules.PersianDigits(term); var arabicTerm = CatalogRules.ArabicDigits(term);
            q = q.Where(x => x.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(term)
                || x.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(persianTerm)
                || x.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(arabicTerm)
                || (x.EnglishName != null && x.EnglishName.Contains(term))
                || (x.Brand != null && x.Brand.Name.Replace("ي", "ی").Replace("ك", "ک").Contains(term))
                || x.Variants.Any(v => v.Sku.Contains(term)));
        }
        q = Status switch
        {
            "archived" => q.Where(x => x.IsArchived),
            "inactive" => q.Where(x => !x.IsArchived && !x.IsActive),
            "published" => q.Where(x => !x.IsArchived && x.IsActive && x.IsPublished),
            "draft" => q.Where(x => !x.IsArchived && x.IsActive && !x.IsPublished),
            _ => q
        };
        if (Published.HasValue && string.IsNullOrEmpty(Status)) q = q.Where(x => !x.IsArchived && (x.IsPublished && x.IsActive) == Published.Value);
        if (CategoryId.HasValue) q = q.Where(x => x.ProductCategories.Any(c => c.CategoryId == CategoryId));
        var rows = q.Select(x => new
        {
            x.Id, x.PersianName, Brand = x.Brand != null ? x.Brand.Name : "—", x.IsPublished, x.IsActive, x.IsArchived, x.ModifiedUtc,
            Sku = x.Variants.Where(v => v.IsActive && !v.IsArchived).OrderBy(v => v.RetailPriceIrr).ThenBy(v => v.Id).Select(v => v.Sku).FirstOrDefault() ?? "-",
            Price = x.Variants.Where(v => v.IsActive && !v.IsArchived).OrderBy(v => v.RetailPriceIrr).ThenBy(v => v.Id).Select(v => (long?)v.RetailPriceIrr).FirstOrDefault(),
            Stock = x.Variants.Where(v => v.IsActive && !v.IsArchived).SelectMany(v => v.InventoryBalances)
                .Where(i => i.IsActive && !i.IsArchived && i.Warehouse.IsActive && !i.Warehouse.IsArchived).Sum(i => (long?)(i.OnHandQuantity - i.ReservedQuantity)) ?? 0
        });
        rows = Availability switch { "in-stock" => rows.Where(x => x.Stock > 0), "out-of-stock" => rows.Where(x => x.Stock <= 0), "low-stock" => rows.Where(x => x.Stock > 0 && x.Stock <= 3), _ => rows };
        TotalPages = Math.Max(1, (int)Math.Ceiling((double)await rows.CountAsync(cancellationToken) / pageSize));
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        var page = await rows.OrderBy(x => x.PersianName).ThenBy(x => x.Id).Skip((PageNumber - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        Items = page.Select(x => new Row(x.Id, x.PersianName, x.Brand, x.Sku, x.Price, x.Stock,
            CatalogAdminService.Status(x.IsActive, x.IsPublished, x.IsArchived), x.ModifiedUtc.Ticks)).ToList();
    }
    public async Task<IActionResult> OnPostTransitionAsync(long id, long revision, string action, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = await admin.TransitionAsync(id, revision, action, ct);
        if (result.Succeeded) Notice = "وضعیت محصول تغییر کرد."; else Error = result.Errors[0].Message;
        return RedirectToPage("/Admin/Products", new { q = Query, status = Status, categoryId = CategoryId, availability = Availability, p = PageNumber });
    }
    public async Task<IActionResult> OnPostDuplicateAsync(long id, long revision, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = await admin.DuplicateAsync(id, revision, ct);
        if (result.Succeeded) return RedirectToPage("/Admin/Products/Edit", new { id = result.Id });
        Error = result.Errors[0].Message; return RedirectToPage("/Admin/Products");
    }
    public record Row(long Id, string Name, string Brand, string Sku, long? PriceIrr, long Stock, string Status, long Revision);
}
