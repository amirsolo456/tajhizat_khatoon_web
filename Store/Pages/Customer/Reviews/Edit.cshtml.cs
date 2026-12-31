using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Store.Services;
namespace Store.Pages.Customer.Reviews;
[Authorize(Policy="CustomerOnly")]
[EnableRateLimiting("customer-review")]
public sealed class EditModel(ProductReviewService reviews):PageModel
{
    [BindProperty]public ReviewInput Input {get;set;}=new();
    public OwnReviewEditor Editor {get;private set;}=null!;
    [TempData]public string? Notice {get;set;}
    public string? Error {get;private set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;
    private async Task<IActionResult?> LoadAsync(string slug,CancellationToken ct)
    {
        if(Id<=0||!await reviews.IsActiveAsync(Id,ct))return Forbid(CustomerPhoneAuth.Scheme);
        var editor=await reviews.ReadOwnerAsync(Id,slug,ct);
        if(editor is null)return NotFound();
        Editor=editor;return null;
    }
    private void CurrentInput()
    {
        Input=Editor.Review is {} item?new ReviewInput{Rating=item.Rating,Text=item.Text,PublicConsent=item.PublicConsent,Revision=item.Revision}:new ReviewInput();
    }
    public async Task<IActionResult> OnGetAsync(string slug,CancellationToken ct)
    {
        if(await LoadAsync(slug,ct) is {} failure)return failure;
        CurrentInput();return Page();
    }
    public async Task<IActionResult> OnPostAsync(string slug,CancellationToken ct)
    {
        if(await LoadAsync(slug,ct) is {} failure)return failure;
        if(!ModelState.IsValid){Error="اطلاعات نظر معتبر نیست.";Response.StatusCode=400;return Page();}
        return await CompleteAsync(slug,await reviews.SaveAsync(Id,slug,Input,ct),ct);
    }
    // A customer can withdraw a previously approved or selected review at any time,
    // including while their product is unavailable. No cooldown on privacy withdrawal.
    public async Task<IActionResult> OnPostWithdrawAsync(string slug,string? revision,CancellationToken ct)
    {
        if(Id<=0)return Forbid(CustomerPhoneAuth.Scheme);
        return await CompleteAsync(slug,await reviews.WithdrawAsync(Id,slug,revision,ct),ct);
    }
    private async Task<IActionResult> CompleteAsync(string slug,ReviewResult result,CancellationToken ct)
    {
        if(result.Outcome==ReviewOutcome.Saved){Notice=result.Message;TempData["Notice"]=result.Message;return RedirectToPage("/Customer/Reviews/Index");}
        if(result.Outcome==ReviewOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        if(result.Outcome==ReviewOutcome.NotFound)return NotFound();
        if(await LoadAsync(slug,ct) is {} failure)return failure;
        Error=result.Message;
        Response.StatusCode=result.Outcome switch{ReviewOutcome.Limited=>429,ReviewOutcome.Conflict=>409,_=>400};
        if(result.Outcome==ReviewOutcome.Conflict){ModelState.Clear();CurrentInput();}
        return Page();
    }
}
