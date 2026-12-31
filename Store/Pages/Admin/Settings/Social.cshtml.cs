using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Settings;

[Authorize(Policy="AdminOnly")]
public sealed class SocialModel(StoreBrandingService branding):PageModel
{
    [BindProperty,StringLength(512)] public string? Instagram {get;set;}
    [BindProperty,StringLength(512)] public string? WhatsApp {get;set;}
    [BindProperty,StringLength(512)] public string? YouTube {get;set;}
    [BindProperty,StringLength(512)] public string? Rubika {get;set;}
    [BindProperty] public string? Revision {get;set;}
    [TempData] public string? Notice {get;set;}
    public SocialLinks? SavedLinks {get;private set;}
    public async Task OnGetAsync(CancellationToken ct)
    {
        var current=await branding.ReadAsync(ct);Revision=current.Revision;SavedLinks=current.Social;
        Instagram=current.Social?.Instagram;WhatsApp=current.Social?.WhatsApp;
        YouTube=current.Social?.YouTube;Rubika=current.Social?.Rubika;
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        foreach(var (platform,value,field) in new[]{("instagram",Instagram,nameof(Instagram)),("whatsapp",WhatsApp,nameof(WhatsApp)),("youtube",YouTube,nameof(YouTube)),("rubika",Rubika,nameof(Rubika))})
            if(!SocialLinks.TryNormalize(platform,value,out _))ModelState.AddModelError(field,"لینک HTTPS معتبر همین شبکه را وارد کنید.");
        if(!ModelState.IsValid){SavedLinks=(await branding.ReadAsync(ct)).Social;return Page();}
        var error=await branding.SaveSocialAsync(new(Instagram,WhatsApp,YouTube,Rubika),Revision,User.FindFirstValue(ClaimTypes.NameIdentifier)??"",ct);
        if(error is not null){ModelState.AddModelError(string.Empty,error);SavedLinks=(await branding.ReadAsync(ct)).Social;return Page();}
        Notice="لینک‌های شبکه‌های اجتماعی ذخیره شد.";return RedirectToPage();
    }
}
