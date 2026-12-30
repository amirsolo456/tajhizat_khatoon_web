using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Inventory;
public sealed class WarehousesModel(WarehouseAdminService service):PageModel
{
    [BindProperty(SupportsGet=true)]public long? EditId{get;set;}
    [BindProperty(SupportsGet=true,Name="q")]public string? Query{get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber{get;set;}=1;
    [BindProperty]public WarehouseInput Input{get;set;}=new();
    [TempData]public string? Notice{get;set;}[TempData]public string? Failure{get;set;}
    public WarehousePage Listing{get;private set;}=new([],1,1,null);
    private async Task<bool> Load(bool edit,CancellationToken ct){var result=await service.LoadAsync(EditId,Query,PageNumber,ct);if(result is null)return false;Listing=result;PageNumber=result.Page;if(edit&&result.Selected is {} row)Input=new(){Name=row.Name,Code=row.Code,Revision=row.ModifiedUtc.Ticks};return true;}
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)=>await Load(true,ct)?Page():NotFound();
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct){if(!await Load(false,ct))return NotFound();if(ModelState.IsValid){var result=await service.SaveAsync(EditId,Input,ct);if(result.Succeeded){Notice="انبار ذخیره شد.";return RedirectToPage();}foreach(var e in result.Errors)ModelState.AddModelError(e.Field.Length==0?"":"Input."+e.Field,e.Message);}return Page();}
    public async Task<IActionResult> OnPostTransitionAsync(long id,long revision,string action,CancellationToken ct){if(!ModelState.IsValid)return BadRequest();var result=await service.TransitionAsync(id,revision,action,ct);if(result.Succeeded)Notice="وضعیت انبار تغییر کرد.";else Failure=result.Errors[0].Message;return RedirectToPage(new{q=Query,p=PageNumber});}
}
