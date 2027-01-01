using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
using Store.Data;

namespace Store.Pages.Admin.Orders;

public sealed class DetailModel(OrderAdminService orders,OrderFulfillmentService fulfillment) : PageModel
{
    public AdminOrderDetail Detail {get;private set;}=null!;
    [TempData]public string? Notice {get;set;}
    [TempData]public string? Failure {get;set;}
    public async Task<IActionResult> OnGetAsync(long id,CancellationToken ct)
    {
        var detail=await orders.ReadAsync(id,ct);if(detail is null)return NotFound();
        Detail=detail;return Page();
    }
    public async Task<IActionResult> OnPostFulfillmentAsync(long id,Guid operation,Guid? revision,OrderFulfillmentState state,
        string? carrier,string? tracking,bool confirmed,CancellationToken ct)
    {
        if(!ModelState.IsValid)return BadRequest();
        if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var adminId))return Forbid();
        if(await fulfillment.AdvanceAsync(adminId,id,operation,revision,state,carrier,tracking,confirmed,ct))
            Notice="وضعیت ارسال یا تحویل ثبت شد.";
        else Failure="عملیات ثبت نشد. وضعیت پرداخت، مرحله قبلی و اطلاعات واقعی تحویل را دوباره بررسی کنید.";
        return RedirectToPage(new{id});
    }
    public async Task<IActionResult> OnPostCancelAsync(long id,string? revision,string? reason,CancellationToken ct)
    {
        if(!ModelState.IsValid)return BadRequest();
        var adminId=User.FindFirstValue(ClaimTypes.NameIdentifier);
        var label=User.Identity?.Name;
        if(string.IsNullOrEmpty(adminId)||string.IsNullOrEmpty(label))return Forbid();
        var result=await orders.CancelAsync(id,revision,reason,adminId,label,ct);
        if(result.Outcome==OrderOutcome.NotFound)return NotFound();
        if(result.Outcome==OrderOutcome.Saved)Notice=result.Message;else Failure=result.Message;
        return RedirectToPage(new{id});
    }
}
