using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Customer.Reviews;
[Authorize(Policy="CustomerOnly")]
public sealed class IndexModel(ProductReviewService reviews):PageModel
{
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber {get;set;}=1;
    public ReviewListing<OwnReview> Listing {get;private set;}=new([],1,1,0);
    [TempData]public string? Notice {get;set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var listing=await reviews.ListOwnerAsync(Id,PageNumber,ct);
        if(listing is null)return Forbid(CustomerPhoneAuth.Scheme);
        Listing=listing;PageNumber=listing.Page;return Page();
    }
}
