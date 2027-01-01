using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;
using Store.Services.Payments;

namespace Store.Pages.Admin.Orders;

public sealed class PaymentReviewModel(PaymentReviewAdminService review,PaymentRuntime runtime,LivePaymentReviewOperations operations):PageModel
{
    public IReadOnlyList<AdminPaymentReviewRow> Rows {get;private set;}=[];
    public IReadOnlyList<AdminPaymentResolutionRow> Resolutions {get;private set;}=[];
    public bool EvidenceEnabled=>operations.Enabled;
    public bool CanInitiate=>runtime.Initiation;
    public bool CanReconcile=>runtime.Reconciliation;
    [TempData] public string? Notice {get;set;}
    private long Id=>long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    public async Task OnGetAsync(CancellationToken ct){Rows=await review.ReadAsync(Id,ct);Resolutions=await review.ResolutionsAsync(Id,ct);}
    public async Task<IActionResult> OnPostObserveAsync(Guid attemptId,Guid operation,CancellationToken ct)
    {
        if(Id<=0||!ModelState.IsValid)return BadRequest();
        if(!EvidenceEnabled)return NotFound();
        Notice=await operations.ObserveAsync(Id,attemptId,operation,ct)
            ?"درخواست بررسی وضعیت پذیرنده ثبت شد؛ استعلام به معنی تأیید پرداخت نیست."
            :"استعلام ممکن نبود؛ نسخه پذیرنده، زمان و وضعیت را بررسی کنید.";
        return RedirectToPage();
    }
    public async Task<IActionResult> OnPostReleaseAsync(Guid attemptId,Guid evidenceId,Guid operation,bool confirmed,CancellationToken ct)
    {
        if(Id<=0||!ModelState.IsValid)return BadRequest();
        if(!EvidenceEnabled)return NotFound();
        Notice=await operations.ReleaseAsync(Id,attemptId,evidenceId,operation,confirmed,ct)
            ?"رزرو طبق مدرک تازه REVERSED آزاد شد. سامانه هیچ بازپرداختی درخواست نکرد."
            :"آزادسازی مجاز نیست؛ مدرک تازه و منطبق یا رزرو معتبر موجود نیست.";
        return RedirectToPage();
    }
    public async Task<IActionResult> OnPostRecordAsync(Guid attemptId,Guid operation,PaymentReviewAction action,CancellationToken ct)
    {
        if(Id<=0||!ModelState.IsValid)return BadRequest();
        Notice=await review.RecordAsync(Id,attemptId,operation,action,ct)
            ?"اقدام بررسی ثبت شد؛ هیچ وضعیت مالی یا موجودی تغییر نکرد."
            :"ثبت اقدام ممکن نبود؛ صفحه را تازه‌سازی کنید.";
        return RedirectToPage();
    }
}
