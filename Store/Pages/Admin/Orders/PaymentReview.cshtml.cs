using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;
using Store.Services.Payments;

namespace Store.Pages.Admin.Orders;

public sealed class PaymentReviewModel(PaymentReviewAdminService review,PaymentRuntime runtime):PageModel
{
    public IReadOnlyList<AdminPaymentReviewRow> Rows {get;private set;}=[];
    public bool CanInitiate=>runtime.Initiation;
    public bool CanReconcile=>runtime.Reconciliation;
    [TempData] public string? Notice {get;set;}
    private long Id=>long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    public async Task OnGetAsync(CancellationToken ct)=>Rows=await review.ReadAsync(Id,ct);
    public async Task<IActionResult> OnPostRecordAsync(Guid attemptId,Guid operation,PaymentReviewAction action,CancellationToken ct)
    {
        if(Id<=0||!ModelState.IsValid)return BadRequest();
        Notice=await review.RecordAsync(Id,attemptId,operation,action,ct)
            ?"اقدام بررسی ثبت شد؛ هیچ وضعیت مالی یا موجودی تغییر نکرد."
            :"ثبت اقدام ممکن نبود؛ صفحه را تازه‌سازی کنید.";
        return RedirectToPage();
    }
}
