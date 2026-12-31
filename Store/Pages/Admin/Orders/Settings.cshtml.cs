using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Orders;

public sealed class SettingsModel(OrderSettingsService settings) : PageModel
{
    [BindProperty] public int ReservationMinutes {get;set;}
    [BindProperty] public string? Revision {get;set;}
    [TempData] public string? Notice {get;set;}
    public async Task OnGetAsync(CancellationToken ct)
    {
        var current=await settings.ReadAsync(ct);ReservationMinutes=current.Minutes;Revision=current.Revision;
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if(ModelState.IsValid&&await settings.SaveAsync(ReservationMinutes,Revision,User.FindFirstValue(ClaimTypes.NameIdentifier)??"",ct))
        {Notice="مدت رزرو سفارش‌های جدید ذخیره شد.";return RedirectToPage();}
        ModelState.AddModelError("", "زمان باید بین ۱ تا ۱۴۴۰ دقیقه باشد؛ اگر تنظیم همزمان تغییر کرده، صفحه را تازه‌سازی کنید.");
        return Page();
    }
}
