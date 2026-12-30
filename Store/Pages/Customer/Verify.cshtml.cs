using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Store.Services;

namespace Store.Pages.Customer;

[EnableRateLimiting("customer-otp")]
public sealed class VerifyModel(CustomerPhoneAuth auth,IDataProtectionProvider protection,CartService cart) : PageModel
{
    [BindProperty,Required(ErrorMessage="کد تأیید را وارد کنید.")] public string Code {get;set;}="";
    [TempData] public string? CartNotice {get;set;}
    public string MaskedPhone {get;private set;}="";
    private (Guid Id,string Phone)? ReadChallenge()
    {
        if(!Request.Cookies.TryGetValue(LoginModel.ChallengeCookie,out var value))return null;
        try
        {
            var pieces=protection.CreateProtector(LoginModel.Purpose).Unprotect(value).Split('|',2);
            if(pieces.Length!=2||!Guid.TryParseExact(pieces[0],"N",out var id)||CustomerPhone.Normalize(pieces[1])!=pieces[1])return null;
            MaskedPhone=pieces[1][..5]+"•••••"+pieces[1][^3..];
            return (id,pieces[1]);
        }
        catch(CryptographicException){return null;}
    }
    public IActionResult OnGet()=>ReadChallenge() is null?RedirectToPage("/Customer/Login"):Page();
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var challenge=ReadChallenge();if(challenge is null)return RedirectToPage("/Customer/Login");
        if(ModelState.IsValid)
        {
            var customer=await auth.VerifyAsync(challenge.Value.Phone,challenge.Value.Id,Code,ct);
            if(customer is not null)
            {
                var merged=await cart.MergeGuestAsync(HttpContext,customer.Id,ct);
                if(merged.Message is not null)CartNotice=merged.Message;
                var identity=new ClaimsIdentity([new Claim(CustomerPhoneAuth.CustomerClaim,customer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))],CustomerPhoneAuth.Scheme);
                await HttpContext.SignInAsync(CustomerPhoneAuth.Scheme,new ClaimsPrincipal(identity),new AuthenticationProperties{IsPersistent=true});
                Response.Cookies.Delete(LoginModel.ChallengeCookie,new CookieOptions{Path="/"});
                return LocalRedirect("/");
            }
        }
        ModelState.AddModelError("","کد نامعتبر، منقضی یا استفاده شده است. در صورت نیاز کد جدید بگیرید.");
        // Do not echo one-time secrets back into the HTML.
        ModelState.Remove(nameof(Code));Code="";
        return Page();
    }
}
