using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

namespace Store.Pages.Admin.Products;

public sealed class CreateModel(KhatoonDbContext db) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    public IReadOnlyList<CategoryOption> Categories { get; private set; } = [];

    private async Task LoadCategoriesAsync(CancellationToken cancellationToken) =>
        Categories = await db.Categories.AsNoTracking().Where(c => c.IsActive && !c.IsArchived)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new CategoryOption(c.Id, c.DisplayName)).ToListAsync(cancellationToken);

    public Task OnGetAsync(CancellationToken cancellationToken) => LoadCategoriesAsync(cancellationToken);

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadCategoriesAsync(cancellationToken);
        if (!ModelState.IsValid) return Page();

        var slug = CatalogRules.Slug(Input.Slug);
        var sku = CatalogRules.Sku(Input.Sku);
        var name = Input.PersianName.Trim();
        if (name.Length == 0) ModelState.AddModelError("Input.PersianName", "نام محصول ضروری است.");
        if (!CatalogRules.IsValidSlug(slug))
            ModelState.AddModelError("Input.Slug", "نامک باید شامل حروف یا اعداد و خط تیره بین بخش‌ها باشد.");
        if (!CatalogRules.IsValidSku(sku))
            ModelState.AddModelError("Input.Sku", "کد کالا باید شامل حروف انگلیسی، عدد، خط تیره، نقطه یا زیرخط باشد.");
        if (!Categories.Any(c => c.Id == Input.CategoryId))
            ModelState.AddModelError("Input.CategoryId", "یک دسته فعال را انتخاب کنید.");
        if (Input.RetailPriceToman is <= 0 or > CatalogRules.MaxToman)
            ModelState.AddModelError("Input.RetailPriceToman", "قیمت باید مثبت و در محدوده مجاز باشد.");
        if (await db.Products.AnyAsync(p => p.Slug == slug, cancellationToken))
            ModelState.AddModelError("Input.Slug", "این نامک قبلاً استفاده شده است.");
        if (await db.ProductVariants.AnyAsync(v => v.Sku == sku, cancellationToken))
            ModelState.AddModelError("Input.Sku", "این کد کالا قبلاً ثبت شده است.");
        if (!ModelState.IsValid) return Page();

        // New products stay drafts until the full media, inventory and publication workflow is available.
        var product = new Store.Data.Product
        {
            PersianName = name,
            Slug = slug,
            FullDescription = Input.Description?.Trim(),
            IsPublished = false
        };
        product.ProductCategories.Add(new ProductCategory { CategoryId = Input.CategoryId });
        product.Variants.Add(new ProductVariant
        {
            Sku = sku,
            RetailPriceIrr = CatalogRules.TomanToIrr(Input.RetailPriceToman),
            IsActive = true
        });
        db.Products.Add(product);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            ModelState.AddModelError(string.Empty, "نامک یا کد کالا در درخواست دیگری ثبت شده است.");
            return Page();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 })
        {
            ModelState.AddModelError(string.Empty, "دسته انتخابی تغییر کرده است. دوباره دسته را انتخاب کنید.");
            return Page();
        }
        return RedirectToPage("/Admin/Products");
    }

    public record CategoryOption(long Id, string Name);

    public sealed class InputModel
    {
        [Required, StringLength(300)] public string PersianName { get; set; } = "";
        [Required, StringLength(200)] public string Slug { get; set; } = "";
        [Required, StringLength(200)] public string Sku { get; set; } = "";
        [Range(typeof(long), "1", "922337203685477580")] public long RetailPriceToman { get; set; }
        [Range(typeof(long), "1", "9223372036854775807")] public long CategoryId { get; set; }
        [StringLength(4000)] public string? Description { get; set; }
    }
}
