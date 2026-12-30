using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Pages.Admin;

[Authorize(Policy = "AdminOnly")]
public sealed class HomepageModel(KhatoonDbContext db) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public HomepageProductGroup Group { get; set; } = HomepageProductGroup.BestSellers;

    [BindProperty]
    public List<long?> ProductIds { get; set; } = [];

    public IReadOnlyList<SelectListItem> ProductOptions { get; private set; } = [];
    public HomepageGroupDefinition Definition => HomepageGroups.All.Single(x => x.Key == Group);
    [TempData] public string? SavedMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(Group)) return BadRequest();
        ProductIds = await db.HomepageProductPlacements.AsNoTracking()
            .Where(x => x.Group == Group && x.Product.IsPublished && x.Product.IsActive && !x.Product.IsArchived)
            .OrderBy(x => x.SortOrder).Select(x => (long?)x.ProductId).ToListAsync(cancellationToken);
        await PrepareFormAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(Group)) return BadRequest();
        if (ProductIds.Count > HomepageGroups.MaxProducts)
            ModelState.AddModelError(string.Empty, "تعداد محصولات بیشتر از ظرفیت این بخش است.");

        var ids = ProductIds.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        if (ids.Distinct().Count() != ids.Count)
            ModelState.AddModelError(string.Empty, "یک محصول را در هر بخش فقط یک بار انتخاب کنید.");

        if (!ModelState.IsValid)
        {
            await PrepareFormAsync(cancellationToken);
            return Page();
        }

        // Revalidate against the database and replace a single group's selection atomically.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var validCount = ids.Count == 0 ? 0 : await db.Products.CountAsync(p =>
            ids.Contains(p.Id) && p.IsPublished && p.IsActive && !p.IsArchived, cancellationToken);
        if (validCount != ids.Count)
        {
            await tx.RollbackAsync(cancellationToken);
            ModelState.AddModelError(string.Empty, "یک یا چند محصول دیگر قابل نمایش نیستند. انتخاب را بازبینی کنید.");
            await PrepareFormAsync(cancellationToken);
            return Page();
        }

        await db.HomepageProductPlacements.Where(x => x.Group == Group).ExecuteDeleteAsync(cancellationToken);
        db.HomepageProductPlacements.AddRange(ids.Select((id, index) => new HomepageProductPlacement
        {
            Group = Group,
            ProductId = id,
            SortOrder = index
        }));
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        SavedMessage = "چیدمان این بخش ذخیره شد.";
        return RedirectToPage("/Admin/Homepage", new { group = Group });
    }

    private async Task PrepareFormAsync(CancellationToken cancellationToken)
    {
        var options = await db.Products.AsNoTracking()
            .Where(p => p.IsPublished && p.IsActive && !p.IsArchived)
            .OrderBy(p => p.PersianName)
            .Select(p => new { p.Id, p.PersianName, p.Slug })
            .ToListAsync(cancellationToken);
        ProductOptions = options.Select(p => new SelectListItem(
            $"{p.PersianName} ({p.Slug})", p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();

        ProductIds = ProductIds.Take(HomepageGroups.MaxProducts).ToList();
        while (ProductIds.Count < HomepageGroups.MaxProducts) ProductIds.Add(null);
    }
}
