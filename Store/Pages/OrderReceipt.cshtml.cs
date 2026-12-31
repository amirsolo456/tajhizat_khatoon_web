using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages;

[Authorize(Policy="CustomerOnly")]
public sealed class OrderReceiptModel(CustomerOrderService orders,OrderRehearsalPolicy policy,OrderLifecycleService lifecycle) : PageModel
{
    public CustomerOrderDetail Detail {get;private set;}=null!;
    public bool ConfirmCancel {get;private set;}
    [TempData] public string? Notice {get;set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;
    public async Task<IActionResult> OnGetAsync(string number,bool confirmCancel,CancellationToken ct)
    {
        var detail=await orders.ReadAsync(Id,number,ct);
        if(detail is null)return NotFound();
        Detail=detail;ConfirmCancel=confirmCancel&&detail.CanCancel;return Page();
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
