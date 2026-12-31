using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Orders;

public sealed class DeliveryPreviewInput
{
    public string? Province {get;set;}
    public string? City {get;set;}
    public string? GoodsToman {get;set;}
}
public sealed class DeliveryModel(DeliveryMethodService methods,DeliveryQuoteService quotes):PageModel
{
    [BindProperty]public DeliveryMethodInput Input {get;set;}=new();
    [BindProperty]public DeliveryPreviewInput Preview {get;set;}=new();
    public IReadOnlyList<DeliveryMethodView> Methods {get;private set;}=[];
    public IReadOnlyList<DeliveryQuoteResult> Quotes {get;private set;}=[];
    public bool Editing {get;private set;}
    public bool Previewed {get;private set;}
    public string? Error {get;private set;}
    [TempData]public string? Notice {get;set;}
    private async Task LoadAsync(CancellationToken ct){Methods=await methods.ListAsync(ct);}
    public async Task<IActionResult> OnGetAsync(long? editId,bool add,CancellationToken ct)
    {
        await LoadAsync(ct);
        if(editId is long id)
        {
            var row=await methods.ReadAsync(id,ct);if(row is null)return NotFound();
            Input=DeliveryMethodService.Input(row);Editing=true;
        }
        else if(add){Input=new DeliveryMethodInput{Kind=Store.Data.DeliveryMethodKind.FixedFee};Editing=true;}
        return Page();
    }
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var adminId))return Forbid();
        Editing=true;await LoadAsync(ct);
        if(!ModelState.IsValid){Error="اطلاعات روش ارسال معتبر نیست.";Response.StatusCode=400;return Page();}
        var result=await methods.SaveAsync(Input,adminId,ct);
        if(result.Outcome==DeliverySaveOutcome.Saved){Notice=result.Message;return RedirectToPage();}
        if(result.Outcome==DeliverySaveOutcome.NotFound)return NotFound();
        if(result.Outcome==DeliverySaveOutcome.Forbidden)return Forbid();
        Error=result.Message;Response.StatusCode=result.Outcome==DeliverySaveOutcome.Conflict?409:400;
        if(result.Outcome==DeliverySaveOutcome.Conflict&&Input.Id>0)
        {
            var row=await methods.ReadAsync(Input.Id,ct);if(row is null)return NotFound();
            ModelState.Clear();Input=DeliveryMethodService.Input(row);
        }
        return Page();
    }
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken ct)
    {
        await LoadAsync(ct);Previewed=true;
        if(!ModelState.IsValid||DeliveryRules.DestinationPart(Preview.Province) is null||DeliveryRules.DestinationPart(Preview.City) is null||
            !DeliveryRules.TryToman(Preview.GoodsToman,out var goods)||goods<=0)
        {
            Error="استان و شهر مشخص و مبلغ کالاها به تومان صحیح و مثبت را وارد کنید.";
            Response.StatusCode=400;return Page();
        }
        Quotes=await quotes.PreviewDestinationAsync(Preview.Province,Preview.City,goods,ct);
        return Page();
    }
}
