using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
using Store.Services.Payments;

namespace Store.Pages;

[Authorize(Policy="CustomerOnly")]
public sealed class OrderReceiptModel(CustomerOrderService orders,OrderRehearsalPolicy policy,OrderLifecycleService lifecycle,PaymentRuntime payments,LivePaymentCustomerActions live) : PageModel
{
    public CustomerOrderDetail Detail {get;private set;}=null!;
    public bool PaymentInitiation=>payments.AllowsCustomer(Id);
    public bool CanCancel=>Detail.CanCancel||live.CanCancel&&Detail.Payment?.CanCancel==true;
    public bool ConfirmCancel {get;private set;}
    public bool PaymentStartFailed {get;private set;}
    [TempData] public string? Notice {get;set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;
    public async Task<IActionResult> OnGetAsync(string number,bool confirmCancel,bool paymentStartFailed,CancellationToken ct)
    {
        var detail=await orders.ReadAsync(Id,number,ct);
        if(detail is null)return NotFound();
        Detail=detail;ConfirmCancel=confirmCancel&&CanCancel;PaymentStartFailed=paymentStartFailed&&!Detail.Order.IsRehearsal;return Page();
    }
    public async Task<IActionResult> OnPostCancelAsync(string number,CancellationToken ct)
    {
        if(Id<=0)return Forbid(CustomerPhoneAuth.Scheme);
        if(!policy.IsRehearsalDatabase)
        {
            if(!live.CanCancel)return NotFound();
            var detail=await orders.ReadAsync(Id,number,ct);
            if(detail is null)return NotFound();
            Notice=await live.CancelAsync(Id,number,ct)?"رزرو بدون پرداخت لغو شد.":"لغو ممکن نیست؛ وضعیت پرداخت یا رزرو نیاز به بررسی دارد.";
            return RedirectToPage(new{number});
        }
        var result=await lifecycle.CancelAsync(Id,number,ct);
        if(result.Outcome==OrderOutcome.NotFound)return NotFound();
        if(result.Outcome==OrderOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        Notice=result.Message;return RedirectToPage(new{number});
    }
}
