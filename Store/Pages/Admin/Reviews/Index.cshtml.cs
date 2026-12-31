using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Reviews;
public sealed class IndexModel(ProductReviewService reviews):PageModel
{
    [BindProperty(SupportsGet=true,Name="status")]public string? Status {get;set;}
    [BindProperty(SupportsGet=true,Name="q")]public string? Query {get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber {get;set;}=1;
    public ReviewListing<AdminReview> Listing {get;private set;}=new([],1,1,0);
    [TempData]public string? Notice {get;set;}
    [TempData]public string? Failure {get;set;}
    public async Task OnGetAsync(CancellationToken ct)
    {
        Status=ProductReviewRules.NormalizeStatus(Status);Query=CatalogRules.SearchText(Query);
        Listing=await reviews.ListAdminAsync(Status,Query,PageNumber,ct);PageNumber=Listing.Page;
    }
    public async Task<IActionResult> OnPostModerateAsync(long id,string? revision,string? action,string? reason,CancellationToken ct)
    {
        if(!ModelState.IsValid)return BadRequest();
        if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var adminId))return Forbid();
        var result=await reviews.ModerateAsync(adminId,id,revision,action,reason,ct);
        if(result.Outcome==ReviewOutcome.NotFound)return NotFound();
        if(result.Outcome==ReviewOutcome.Forbidden)return Forbid();
        if(result.Outcome==ReviewOutcome.Saved)Notice=result.Message;else Failure=result.Message;
        return RedirectToPage(new{status=ProductReviewRules.NormalizeStatus(Status),q=CatalogRules.SearchText(Query),p=PageNumber});
    }
}
