using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

namespace Store.Pages.Customer;

[Authorize(Policy="CustomerOnly")]
public sealed class AddressesModel(CustomerAddressService addresses,KhatoonDbContext db) : PageModel
{
    [BindProperty] public AddressInput Input {get;set;}=new();
    public IReadOnlyList<CustomerAddress> Addresses {get;private set;}=[];
    [TempData] public string? Notice {get;set;}
    public string? Error {get;private set;}
    public bool Editing {get;private set;}
    public bool ShowForm {get;private set;}
    public CustomerAddress? ConfirmDelete {get;private set;}
    public CustomerAddress? OriginalAddress=>Editing?Addresses.SingleOrDefault(a=>a.Id==Input.Id):null;
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if(Id<=0||!await addresses.IsActiveAsync(Id,ct))return false;
        Addresses=await addresses.ListAsync(Id,ct);
        return true;
    }
    public async Task<IActionResult> OnGetAsync(long? edit,bool add,long? remove,CancellationToken ct)
    {
        if(!await LoadAsync(ct))return Forbid(CustomerPhoneAuth.Scheme);
        if(edit.HasValue||remove.HasValue)
        {
            var address=Addresses.SingleOrDefault(a=>a.Id==(edit??remove));
            if(address is null)return NotFound();
            if(remove.HasValue){ConfirmDelete=address;return Page();}
            Input=AddressInput.From(address);Editing=true;ShowForm=true;
        }
        else if(add)
        {
            var customer=await db.Customers.AsNoTracking().Where(c=>c.Id==Id&&c.IsActive).Select(c=>new {c.Name,c.Phone}).SingleOrDefaultAsync(ct);
            if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
            Input.RecipientName=customer.Name;Input.RecipientPhone=customer.Phone;ShowForm=true;
        }
        return Page();
    }
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if(!await LoadAsync(ct))return Forbid(CustomerPhoneAuth.Scheme);
        if(Input.Id!=0&&!Addresses.Any(a=>a.Id==Input.Id))return NotFound();
        Editing=Input.Id>0;ShowForm=true;
        if(!ModelState.IsValid){Error="اطلاعات آدرس معتبر نیست.";return Page();}
        var result=await addresses.ChangeAsync(Id,AddressChange.Save,Input.Id,Input.Revision,Input,ct);
        if(result.Outcome==AddressOutcome.Invalid)
        {
            foreach(var error in result.Errors??new Dictionary<string,string>())ModelState.AddModelError("Input."+error.Key,error.Value);
            Error=result.Message;return Page();
        }
        return await CompleteAsync(result,ct);
    }
    public async Task<IActionResult> OnPostDefaultAsync(long id,string? revision,CancellationToken ct)
    {
        if(Id<=0)return Forbid(CustomerPhoneAuth.Scheme);
        return await CompleteAsync(await addresses.ChangeAsync(Id,AddressChange.Default,id,revision,null,ct),ct);
    }
    public async Task<IActionResult> OnPostDeleteAsync(long id,string? revision,CancellationToken ct)
    {
        if(Id<=0)return Forbid(CustomerPhoneAuth.Scheme);
        return await CompleteAsync(await addresses.ChangeAsync(Id,AddressChange.Delete,id,revision,null,ct),ct);
    }
    private async Task<IActionResult> CompleteAsync(AddressResult result,CancellationToken ct)
    {
        if(result.Outcome==AddressOutcome.Saved){Notice=result.Message;return RedirectToPage();}
        if(result.Outcome==AddressOutcome.NotFound)return NotFound();
        if(result.Outcome==AddressOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        if(!await LoadAsync(ct))return Forbid(CustomerPhoneAuth.Scheme);
        Error=result.Message;ShowForm=false;Editing=false;ModelState.Clear();
        Response.StatusCode=409;
        return Page();
    }
}
