using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Products;

public sealed class CreateModel(CatalogAdminService admin) : PageModel
{
    [BindProperty] public ProductEditorInput Input { get; set; } = new();
    public ProductEditorForm Form { get; private set; } = null!;
    private async Task LoadAsync(CancellationToken ct) => Form = new(Input, await admin.CategoriesAsync(ct), await admin.BrandsAsync(ct), false, []);
    public Task OnGetAsync(CancellationToken ct) => LoadAsync(ct);
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await admin.CreateAsync(Input, ct);
            if (result.Succeeded)
            {
                TempData["Notice"] = $"محصول ذخیره شد. کد کالا: {result.Sku}";
                return RedirectToPage("/Admin/Media/Index", new {kind="product",id=result.Id});
            }
            foreach (var e in result.Errors) ModelState.AddModelError(e.Field.Length == 0 ? "" : "Input." + e.Field, e.Message);
        }
        await LoadAsync(ct); return Page();
    }
}
