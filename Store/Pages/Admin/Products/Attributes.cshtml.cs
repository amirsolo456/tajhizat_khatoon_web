using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Products;
public sealed class AttributesModel(VariantAttributesService service):PageModel
{
    [BindProperty(SupportsGet=true)]public long ScopeId{get;set;}
    [BindProperty(SupportsGet=true)]public long? VariantId{get;set;}
    [BindProperty]public long Revision{get;set;}
    [BindProperty]public List<long> ValueIds{get;set;}=[];
    [TempData]public string? Notice{get;set;}
    public VariantAttributeEditor Editor{get;private set;}=null!;
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var model=await service.LoadAsync(ScopeId,VariantId,ct);if(model is null)return NotFound();
        Editor=model;VariantId=model.VariantId;Revision=model.Revision;ValueIds=model.Choices.Where(v=>v.Selected).Select(v=>v.Id).ToList();return Page();
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var model=await service.LoadAsync(ScopeId,VariantId,ct);if(model is null||!VariantId.HasValue)return NotFound();Editor=model;
        if(ModelState.IsValid)
        {
            var result=await service.SaveAsync(ScopeId,VariantId.Value,Revision,ValueIds,ct);
            if(result.Succeeded){Notice="ویژگی‌های تنوع ذخیره شد.";return RedirectToPage(new{scopeId=ScopeId,variantId=VariantId});}
            foreach(var e in result.Errors)ModelState.AddModelError("",e.Message);
        }
        return Page();
    }
}
