using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Settings;

[Authorize(Policy="AdminOnly")]
[RequestSizeLimit(MediaStorage.MaximumRequestBytes)]
[RequestFormLimits(MultipartBodyLengthLimit=MediaStorage.MaximumRequestBytes)]
public sealed class BrandingModel(StoreBrandingService branding) : PageModel
{
    [BindProperty] public IFormFile? Logo {get;set;}
    [BindProperty] public string? Revision {get;set;}
    [TempData] public string? Notice {get;set;}
    public StoreBrandingView Current {get;private set;} = new(Store.Data.StoreBranding.DefaultLogo,"",true);
    public async Task OnGetAsync(CancellationToken ct)
    {
        Current=await branding.ReadAsync(ct);Revision=Current.Revision;
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if(ModelState.IsValid)
        {
            var error=await branding.SaveAsync(Logo,Revision,User.FindFirstValue(ClaimTypes.NameIdentifier)??"",ct);
            if(error is null){Notice="لوگوی مشترک فروشگاه به‌روزرسانی شد.";return RedirectToPage();}
            ModelState.AddModelError(nameof(Logo),error);
        }
        Current=await branding.ReadAsync(ct);
        return Page();
    }
}
