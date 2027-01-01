using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Products;
public sealed class VariantsModel(VariantAdminService service):PageModel
{
    [BindProperty(SupportsGet=true)]public long ScopeId{get;set;}
    [BindProperty(SupportsGet=true)]public long? EditId{get;set;}
    [BindProperty(SupportsGet=true,Name="q")]public string? Query{get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber{get;set;}=1;
    [BindProperty]public VariantInput Input{get;set;}=new();
    [TempData]public string? Notice{get;set;}[TempData]public string? Failure{get;set;}
    public VariantAdminPage Listing{get;private set;}=null!;
    private async Task<bool> Load(bool edit,CancellationToken ct){var result=await service.LoadAsync(ScopeId,EditId,Query,PageNumber,ct);if(result is null)return false;Listing=result;PageNumber=result.Page;if(edit&&result.Selected is not null)Input=result.Selected.ToInput();return true;}
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)=>await Load(true,ct)?Page():NotFound();
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if(!await Load(false,ct))return NotFound();if(ModelState.IsValid){var result=await service.SaveAsync(ScopeId,EditId,Input,ct);if(result.Succeeded){Notice=$"تنوع ذخیره شد. کد کالا: {result.Sku}";return RedirectToPage(new{scopeId=ScopeId});}foreach(var e in result.Errors)ModelState.AddModelError(e.Field.Length==0?"":"Input."+e.Field,e.Message);}return Page();
    }
    public async Task<IActionResult> OnPostTransitionAsync(long id,long revision,string action,CancellationToken ct)
    {
        if(!ModelState.IsValid)return BadRequest();var result=await service.TransitionAsync(ScopeId,id,revision,action,ct);if(result.Succeeded)Notice="وضعیت تغییر کرد.";else Failure=result.Errors[0].Message;return RedirectToPage(new{scopeId=ScopeId,q=Query,p=PageNumber});
    }
}
