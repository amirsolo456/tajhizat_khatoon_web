using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Managers;
public sealed class IndexModel(AdminSmsAuth sms) : PageModel
{
    public IReadOnlyList<AdminSmsAuth.Manager> Managers {get;private set;}=[];
    [BindProperty] public string Phone {get;set;}="";
    [TempData] public string? Notice {get;set;}
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if(!await sms.IsOwnerAsync(User,ct))return Forbid();
        Managers=await sms.ListAsync(ct);return Page();
    }
    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if(!await sms.IsOwnerAsync(User,ct))return Forbid();
        Notice=await sms.AddAsync(User,Phone,ct)?"دسترسی مدیر اضافه شد.":"شماره معتبر نیست یا دسترسی قبلاً ثبت شده است.";
        return RedirectToPage();
    }
    public async Task<IActionResult> OnPostDisableAsync(long id,CancellationToken ct)
    {
        if(!await sms.IsOwnerAsync(User,ct))return Forbid();
        Notice=await sms.DisableAsync(User,id,ct)?"دسترسی مدیر غیرفعال شد.":"تغییر دسترسی انجام نشد.";
        return RedirectToPage();
    }
}
