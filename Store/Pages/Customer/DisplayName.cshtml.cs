using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Customer;

[Authorize(Policy="CustomerOnly")]
public sealed class DisplayNameModel(CustomerDisplayNameService names) : PageModel
{
    [BindProperty] public string? DisplayName {get;set;}
    [BindProperty] public bool PublicConsent {get;set;}
    private long Id=>long.Parse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)!.Value,System.Globalization.CultureInfo.InvariantCulture);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        TempData.Keep("CartNotice");
        var customer=await names.ReadOwnerAsync(Id,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        if(customer.DecisionUtc.HasValue)return LocalRedirect("/");
        // Private account Name may be suggested only here, after authentication.
        // Saving a label and checking public consent are explicit independent decisions.
        DisplayName=CustomerDisplayNameRules.Normalize(customer.PrivateName);
        PublicConsent=false;
        return Page();
    }
    public Task<IActionResult> OnPostAsync(CancellationToken ct)=>CompleteAsync(false,ct);
    public Task<IActionResult> OnPostSkipAsync(CancellationToken ct)=>CompleteAsync(true,ct);
    private async Task<IActionResult> CompleteAsync(bool skip,CancellationToken ct)
    {
        TempData.Keep("CartNotice");
        var customer=await names.ReadOwnerAsync(Id,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        if(customer.DecisionUtc.HasValue)return LocalRedirect("/");
        if(!skip&&!ModelState.IsValid)return Page();
        var result=await names.CompleteFirstAsync(Id,DisplayName,PublicConsent,skip,ct);
        if(result.Outcome==CustomerDisplayNameOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        if(result.Outcome==CustomerDisplayNameOutcome.Saved)return LocalRedirect("/");
        if(result.Outcome==CustomerDisplayNameOutcome.Conflict&&
            (await names.ReadOwnerAsync(Id,ct))?.DecisionUtc is not null)return LocalRedirect("/");
        ModelState.AddModelError(nameof(DisplayName),result.Message);
        return Page();
    }
}
