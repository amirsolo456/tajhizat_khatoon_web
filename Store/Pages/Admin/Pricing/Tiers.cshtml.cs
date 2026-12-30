using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Pricing;
public sealed class TiersModel(PriceTierAdminService service):PageModel
{
    [BindProperty(SupportsGet=true)]public long VariantId{get;set;}
    [BindProperty(SupportsGet=true)]public long? EditId{get;set;}
    [BindProperty]public TierInput Input{get;set;}=new();
    [TempData]public string? Notice{get;set;}[TempData]public string? Failure{get;set;}
    public TierEditor Editor{get;private set;}=null!;
    private async Task<bool> Load(bool edit,CancellationToken ct){var result=await service.LoadAsync(VariantId,EditId,ct);if(result is null)return false;Editor=result;if(edit&&result.Selected is {} row)Input=new(){MinimumQuantity=row.MinimumQuantity,MaximumQuantity=row.MaximumQuantity,PriceToman=row.PriceIrr/10m,ValidFromUtc=row.ValidFromUtc,ValidToUtc=row.ValidToUtc,Revision=row.ModifiedUtc.Ticks};return true;}
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)=>await Load(true,ct)?Page():NotFound();
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if(!await Load(false,ct))return NotFound();if(ModelState.IsValid){var result=await service.SaveAsync(VariantId,EditId,Input,ct);if(result.Succeeded){Notice="پله قیمت ذخیره شد.";return RedirectToPage(new{variantId=VariantId});}foreach(var e in result.Errors)ModelState.AddModelError(e.Field.Length==0?"":"Input."+e.Field,e.Message);}return Page();
    }
    public async Task<IActionResult> OnPostTransitionAsync(long id,long revision,string action,CancellationToken ct)
    {if(!ModelState.IsValid)return BadRequest();var result=await service.TransitionAsync(VariantId,id,revision,action,ct);if(result.Succeeded)Notice="وضعیت تغییر کرد.";else Failure=result.Errors[0].Message;return RedirectToPage(new{variantId=VariantId});}
}
