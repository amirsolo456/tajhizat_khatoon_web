using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Pages.Admin.Products;
public sealed class CreateModel(KhatoonDbContext db) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    public void OnGet() { }
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return Page();
        if (await db.Products.AnyAsync(x => x.Slug == Input.Slug, cancellationToken)) { ModelState.AddModelError("Input.Slug", "این نامک قبلاً استفاده شده است."); return Page(); }
        if (Input.RetailPriceToman < 0) { ModelState.AddModelError("Input.RetailPriceToman", "قیمت نامعتبر است."); return Page(); }
        var product = new Store.Data.Product { PersianName = Input.PersianName.Trim(), Slug = Input.Slug.Trim(), FullDescription = Input.Description, IsPublished = Input.Publish };
        product.Variants.Add(new Store.Data.ProductVariant { Sku = Input.Sku.Trim(), RetailPriceIrr = checked(Input.RetailPriceToman * 10), IsActive = true }); db.Products.Add(product); await db.SaveChangesAsync(cancellationToken); return RedirectToPage("/Admin/Products");
    }
    public sealed class InputModel { [Required, StringLength(300)] public string PersianName { get; set; } = ""; [Required, StringLength(200)] public string Slug { get; set; } = ""; [Required, StringLength(200)] public string Sku { get; set; } = ""; [Range(0, long.MaxValue)] public long RetailPriceToman { get; set; } [StringLength(4000)] public string? Description { get; set; } public bool Publish { get; set; } }
}
