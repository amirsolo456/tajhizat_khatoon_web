using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Products;

public sealed class EditModel(CatalogAdminService admin) : PageModel
{
    [BindProperty] public ProductEditorInput Input { get; set; } = new();
    public ProductEditorForm Form { get; private set; } = null!;
    public string Status { get; private set; } = "";
    public long Id { get; private set; }
    public string ProductName { get; private set; } = "";
    [TempData] public string? Notice { get; set; }
    private async Task LoadAsync(ProductEditorSnapshot snapshot, CancellationToken ct)
    {
        Status = snapshot.Status;
        ProductName = snapshot.Input.PersianName;
        Form = new(Input, await admin.CategoriesAsync(ct), await admin.BrandsAsync(ct), true, snapshot.Skus);
    }
    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct)
    {
        Id = id;
        var snapshot = await admin.GetAsync(id, ct);
        if (snapshot is null) return NotFound();
        if (snapshot.Status == "archived") return RedirectToPage("/Admin/Products", new { status = "archived" });
        Input = snapshot.Input; await LoadAsync(snapshot, ct); return Page();
    }
    public async Task<IActionResult> OnPostAsync(long id, CancellationToken ct)
    {
        Id = id;
        var snapshot = await admin.GetAsync(id, ct);
        if (snapshot is null) return NotFound();
        if (ModelState.IsValid)
        {
            var result = await admin.EditAsync(id, Input, ct);
            if (result.Succeeded) { Notice = "اطلاعات محصول ذخیره شد."; return RedirectToPage(new { id }); }
            foreach (var e in result.Errors) ModelState.AddModelError(e.Field.Length == 0 ? "" : "Input." + e.Field, e.Message);
        }
        await LoadAsync(snapshot, ct); return Page();
    }
}
