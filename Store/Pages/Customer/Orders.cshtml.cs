using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Customer;

[Authorize(Policy="CustomerOnly")]
public sealed class OrdersModel(CustomerOrderService orders) : PageModel
{
    [BindProperty(SupportsGet=true,Name="status")]public string? Status {get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber {get;set;}=1;
    public CustomerOrderPage Listing {get;private set;}=new([],1,1,0);
    public bool RehearsalAvailable=>orders.RehearsalAvailable;
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Status=CustomerOrderService.NormalizeStatus(Status);
        var result=await orders.ListAsync(Id,Status,PageNumber,ct);
        if(result is null)return Forbid(CustomerPhoneAuth.Scheme);
        Listing=result;PageNumber=result.Page;return Page();
    }
}
