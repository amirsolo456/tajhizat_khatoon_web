using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

namespace Store.Pages.Customer;

[Authorize(Policy="CustomerOnly")]
public sealed class IndexModel(KhatoonDbContext db) : PageModel
{
    [BindProperty] public string? Name {get;set;}
    public string Phone {get;private set;}="";
    [TempData] public string? Notice {get;set;}
    private long Id=>long.Parse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)!.Value,System.Globalization.CultureInfo.InvariantCulture);
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var customer=await db.Customers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        Phone=customer.Phone;Name=customer.Name;return Page();
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var customer=await db.Customers.SingleOrDefaultAsync(x=>x.Id==Id&&x.IsActive,ct);
        if(customer is null)return Forbid(CustomerPhoneAuth.Scheme);
        Phone=customer.Phone;
        Name=Name?.Trim();
        if(!ModelState.IsValid||string.IsNullOrWhiteSpace(Name)||Name.Length>200)
        {ModelState.AddModelError(nameof(Name),"نام و نام خانوادگی ضروری و حداکثر ۲۰۰ نویسه است.");return Page();}
        customer.Name=Name;customer.ModifiedUtc=DateTime.UtcNow;
        try{await db.SaveChangesAsync(ct);}
        catch(DbUpdateException){ModelState.AddModelError("","ذخیره اطلاعات انجام نشد.");return Page();}
        Notice="اطلاعات حساب ذخیره شد.";return RedirectToPage();
    }
}
