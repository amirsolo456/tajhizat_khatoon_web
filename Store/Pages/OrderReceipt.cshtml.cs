using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;
using Store.Services;

namespace Store.Pages;

[Authorize(Policy="CustomerOnly")]
public sealed class OrderReceiptModel(OrderRehearsalPolicy policy,OrderService orders,OrderLifecycleService lifecycle) : PageModel
{
    public Order Order {get;private set;}=null!;
    [TempData] public string? Notice {get;set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;
    public async Task<IActionResult> OnGetAsync(string number,CancellationToken ct)
    {
        if(!policy.IsRehearsalDatabase)return NotFound();
        var order=await orders.ReadAsync(Id,number,ct);
        if(order is null)return NotFound();
        Order=order;return Page();
    }
    public async Task<IActionResult> OnPostCancelAsync(string number,CancellationToken ct)
    {
        if(!policy.IsRehearsalDatabase)return NotFound();
        if(Id<=0)return Forbid(CustomerPhoneAuth.Scheme);
        var result=await lifecycle.CancelAsync(Id,number,ct);
        if(result.Outcome==OrderOutcome.NotFound)return NotFound();
        if(result.Outcome==OrderOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        Notice=result.Message;return RedirectToPage(new{number});
    }
}
