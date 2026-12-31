using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

namespace Store.Pages.Customer;

[Authorize(Policy="CustomerOnly")]
public sealed class IndexModel(KhatoonDbContext db,CustomerDisplayNameService names) : PageModel
{
    [BindProperty] public string? Name {get;set;}
    [BindProperty] public string? DisplayName {get;set;}
    [BindProperty] public bool PublicConsent {get;set;}
    [BindProperty] public string? DisplayRevision {get;set;}
    public bool PublicConsentActive {get;private set;}
    public string Phone {get;private set;}="";
    [TempData] public string? Notice {get;set;}
    private long Id=>long.Parse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)!.Value,System.Globalization.CultureInfo.InvariantCulture);

    private void DisplayDetails(Store.Data.Customer customer)
    {
        DisplayName=customer.DisplayName;
        DisplayRevision=customer.DisplayNameDecisionUtc?.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)??"";
        PublicConsentActive=customer.DisplayNameConsentUtc.HasValue;
        // Every change of the display-name form is an explicit choice regarding publication.
        PublicConsent=false;
        ModelState.Remove(nameof(DisplayName));ModelState.Remove(nameof(PublicConsent));ModelState.Remove(nameof(DisplayRevision));
    }
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var customer=await db.Customers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        Phone=customer.Phone;Name=customer.Name;DisplayDetails(customer);return Page();
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var customer=await db.Customers.SingleOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        Phone=customer.Phone;DisplayDetails(customer);
        Name=Name?.Trim();
        if(!ModelState.IsValid||string.IsNullOrWhiteSpace(Name)||Name.Length>200)
        {ModelState.AddModelError(nameof(Name),"نام و نام خانوادگی ضروری و حداکثر ۲۰۰ نویسه است.");return Page();}
        customer.Name=Name;customer.ModifiedUtc=DateTime.UtcNow;
        try{await db.SaveChangesAsync(ct);}
        catch(DbUpdateException){ModelState.AddModelError("","ذخیره اطلاعات انجام نشد.");return Page();}
        Notice="اطلاعات حساب ذخیره شد.";return RedirectToPage();
    }
    public async Task<IActionResult> OnPostDisplayNameAsync(CancellationToken ct)
    {
        var customer=await db.Customers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        Phone=customer.Phone;Name=customer.Name;ModelState.Remove(nameof(Name));
        PublicConsentActive=customer.DisplayNameConsentUtc.HasValue;
        if(!ModelState.IsValid)return Page();
        var result=await names.ChangeAsync(Id,DisplayName,PublicConsent,DisplayRevision,ct);
        if(result.Outcome==CustomerDisplayNameOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        if(result.Outcome==CustomerDisplayNameOutcome.Saved){Notice=result.Message;return RedirectToPage();}
        if(result.Outcome==CustomerDisplayNameOutcome.Conflict)
        {
            // Refresh actual revision and existing authorization state on conflict.
            var latest=await db.Customers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
            if(latest is null)return Forbid(CustomerPhoneAuth.Scheme);
            DisplayDetails(latest);
        }
        ModelState.AddModelError(nameof(DisplayName),result.Message);
        return Page();
    }
}
