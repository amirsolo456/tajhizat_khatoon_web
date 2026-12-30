using Microsoft.AspNetCore.Authentication;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Store.Services;

namespace Store.Pages.Customer;

[EnableRateLimiting("customer-otp")]
public sealed class LoginModel(CustomerPhoneAuth auth,IDataProtectionProvider protection,IWebHostEnvironment environment) : PageModel
{
    internal const string ChallengeCookie="Khatoon.CustomerOtp";
    internal const string Purpose="Khatoon.CustomerOtp.v1";
    [BindProperty,Required(ErrorMessage="شماره موبایل را وارد کنید.")] public string Phone {get;set;}="";
    public bool Enabled=>auth.Enabled;
    public async Task<IActionResult> OnGetAsync()
        =>(await HttpContext.AuthenticateAsync(CustomerPhoneAuth.Scheme)).Succeeded?RedirectToPage("/Customer/Index"):Page();
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if(!ModelState.IsValid)return Page();
        var result=await auth.RequestAsync(Phone,ct);
        if(result.ChallengeId is not {} id||result.Phone is null)
        {ModelState.AddModelError("",result.Message);return Page();}
        var cookie=protection.CreateProtector(Purpose).Protect(id.ToString("N")+"|"+result.Phone);
        Response.Cookies.Append(ChallengeCookie,cookie,new CookieOptions{HttpOnly=true,SameSite=SameSiteMode.Lax,Secure=Request.IsHttps||!environment.IsDevelopment(),MaxAge=TimeSpan.FromMinutes(5),IsEssential=true,Path="/"});
        return RedirectToPage("/Customer/Verify");
    }
}
