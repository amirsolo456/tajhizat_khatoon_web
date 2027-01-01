using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Store.Data;
using Store.Services;

namespace Store.Pages.Account;

[EnableRateLimiting("admin-login")]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class LoginModel(SignInManager<AdminUser> signInManager, UserManager<AdminUser> users,
    AdminSmsAuth sms, IDataProtectionProvider protection, IWebHostEnvironment environment) : PageModel
{
    private const string Cookie="Khatoon.AdminOtp";
    private const string Purpose="Khatoon.AdminOtp.v1";
    [BindProperty] public LoginInput Input { get; set; } = new();
    [BindProperty] public string? Phone {get;set;}
    [BindProperty] public string? Code {get;set;}
    [BindProperty] public string? ChallengeToken {get;set;}
    public bool SmsConfigured=>sms.Configured;
    public bool EmergencyAllowed {get;private set;}
    public bool IsEmergency {get;private set;}
    public bool AwaitingCode {get;private set;}
    public async Task<IActionResult> OnGetAsync(bool emergency=false)
    {
        EmergencyAllowed=await sms.EmergencyAllowedAsync(HttpContext.RequestAborted);
        if(SmsConfigured&&(await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme)).Succeeded)return LocalRedirect("/admin");
        IsEmergency=emergency&&EmergencyAllowed;
        if(SmsConfigured&&!IsEmergency&&Request.Cookies[Cookie] is {Length:>0 and <=2048} challenge)
        {ChallengeToken=challenge;AwaitingCode=true;}
        return Page();
    }
    public async Task<IActionResult> OnPostRequestAsync(CancellationToken ct)
    {
        if(!SmsConfigured)return NotFound();
        ModelState.Clear();
        EmergencyAllowed=await sms.EmergencyAllowedAsync(ct);
        var phone=CustomerPhone.Normalize(Phone);
        if(phone is null){ModelState.AddModelError("","شماره موبایل ایران معتبر نیست.");return Page();}
        if(!sms.Enabled){ModelState.AddModelError("","ورود پیامکی در دسترس نیست؛ بعداً تلاش کنید.");return Page();}
        var id=await sms.RequestAsync(phone,ct);
        ChallengeToken=protection.CreateProtector(Purpose).Protect(id.ToString("N")+"|"+phone);
        Response.Cookies.Append(Cookie,ChallengeToken,new CookieOptions
        {HttpOnly=true,SameSite=SameSiteMode.Strict,Secure=!environment.IsDevelopment()||Request.IsHttps,MaxAge=TimeSpan.FromMinutes(5),IsEssential=true,Path="/"});
        // Render the next form directly. A redirect can lose the challenge cookie or
        // land on a stale mobile-number page. The protected, purpose-specific token
        // is also carried in the same-origin anti-forgery-protected form body.
        AwaitingCode=true;Phone=null;Code=null;return Page();
    }
    public async Task<IActionResult> OnPostVerifyAsync(CancellationToken ct)
    {
        if(!SmsConfigured)return NotFound();
        ModelState.Clear();
        EmergencyAllowed=await sms.EmergencyAllowedAsync(ct);
        AwaitingCode=true;
        var cookie=Request.Cookies[Cookie];
        var form=ChallengeToken;
        // A missing challenge cookie may occur behind a proxy or a restrictive browser.
        // Fall back only to the same encrypted one-time challenge from the POST body.
        // Never accept contradictory cookie and form challenges.
        var raw=cookie is not null&&form is not null&&!string.Equals(cookie,form,StringComparison.Ordinal)
            ?null:cookie??form;
        ChallengeToken=raw is {Length:>0 and <=2048}?raw:null;
        if(ChallengeToken is { } protectedToken)
        {
            string? decoded=null;
            try{decoded=protection.CreateProtector(Purpose).Unprotect(protectedToken);}catch(System.Security.Cryptography.CryptographicException){}
            var parts=decoded?.Split('|');
            if(parts is {Length:2}&&Guid.TryParseExact(parts[0],"N",out var id))
            {
                var verified=await sms.VerifyAsync(parts[1],id,Code??"",ct);
                if(verified is {} v)
                {
                    ClearCookie();
                    await signInManager.SignInWithClaimsAsync(v.User,new AuthenticationProperties{IsPersistent=false,AllowRefresh=false},new[]{new Claim(AdminSmsAuth.Claim,v.Binding)});
                    return LocalRedirect("/admin");
                }
            }
        }
        ModelState.AddModelError("","کد نامعتبر یا منقضی شده است. دوباره تلاش کنید.");
        if(ChallengeToken is null){ClearCookie();AwaitingCode=false;}
        Code="";return Page();
    }
    private void ClearCookie()=>Response.Cookies.Delete(Cookie,new CookieOptions{Path="/",Secure=!environment.IsDevelopment()||Request.IsHttps,SameSite=SameSiteMode.Strict,HttpOnly=true});
    public IActionResult OnPostRestart(){ClearCookie();return RedirectToPage("/Account/Login");}
    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        // Preserve legacy password route while feature is not configured. During onboarding
        // emergency password works only for the explicitly bound, existing owner.
        EmergencyAllowed=await sms.EmergencyAllowedAsync(HttpContext.RequestAborted);
        if(SmsConfigured&&!EmergencyAllowed)return NotFound();
        IsEmergency=SmsConfigured;
        if(!ModelState.IsValid)return Page();
        var user=await users.FindByNameAsync(Input.Email.Trim());
        if(user is not null && (!SmsConfigured||(user.Id==sms.OwnerId&&await users.IsInRoleAsync(user,"Administrator"))))
        {
            var result=await signInManager.PasswordSignInAsync(user,Input.Password,!SmsConfigured&&Input.RememberMe,lockoutOnFailure:true);
            if(result.Succeeded)return LocalRedirect(Url.IsLocalUrl(returnUrl)?returnUrl!:"/admin");
        }
        ModelState.AddModelError(string.Empty,"ورود ناموفق بود. اطلاعات ورود را بررسی کنید یا بعداً دوباره تلاش کنید.");
        return Page();
    }
    public sealed class LoginInput
    {
        [Required(ErrorMessage="ایمیل ضروری است."),EmailAddress(ErrorMessage="ایمیل معتبر نیست."),StringLength(256)] public string Email{get;set;}="";
        [Required(ErrorMessage="رمز عبور ضروری است."),DataType(DataType.Password),StringLength(1024)] public string Password{get;set;}="";
        public bool RememberMe{get;set;}
    }
}
