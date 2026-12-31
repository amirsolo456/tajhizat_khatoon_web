using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Store.Data;
using Store.Services;

namespace Store.Pages.Customer;

[EnableRateLimiting("customer-otp")]
public sealed class VerifyModel(CustomerPhoneAuth auth,IDataProtectionProvider protection,CartService cart,KhatoonDbContext db) : PageModel
{
    [BindProperty,Required(ErrorMessage="کد تأیید را وارد کنید.")] public string Code {get;set;}="";
    [TempData] public string? CartNotice {get;set;}
    public string MaskedPhone {get;private set;}="";
    public bool Enabled=>auth.Enabled;
    public int? ResendRemainingSeconds {get;private set;}
    // Read-only UI metadata: the actual OTP service still enforces the per-number timing,
    // hourly limit, provider availability, and IP rate limiter on every new request.
    private async Task LoadResendDisplayAsync((Guid Id,string Phone) challenge,CancellationToken ct)
    {
        if(!Enabled)return;
        try
        {
            var state=await db.CustomerOtps.AsNoTracking().Where(x=>x.Phone==challenge.Phone&&x.ChallengeId==challenge.Id)
                .Select(x=>new{x.LastSentUtc,x.WindowStartUtc,x.SendCount}).SingleOrDefaultAsync(ct);
            if(state is null)return;
            var now=DateTime.UtcNow;
            var next=state.LastSentUtc.AddSeconds(60);
            var windowEnd=state.WindowStartUtc.AddHours(1);
            if(state.SendCount>=5&&windowEnd>next&&windowEnd>now)next=windowEnd;
            ResendRemainingSeconds=(int)Math.Max(0,Math.Ceiling((next-now).TotalSeconds));
        }
        catch(SqlException){ /* A missing display timer must not prevent entering a valid OTP. */ }
    }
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
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var challenge=ReadChallenge();if(challenge is null)return RedirectToPage("/Customer/Login");
        await LoadResendDisplayAsync(challenge.Value,ct);
        return Page();
    }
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
                return customer.DisplayNameDecisionUtc is null?RedirectToPage("/Customer/DisplayName"):LocalRedirect("/");
            }
        }
        ModelState.AddModelError("","کد نامعتبر، منقضی یا استفاده شده است. در صورت نیاز کد جدید بگیرید.");
        // Do not echo one-time secrets back into the HTML.
        ModelState.Remove(nameof(Code));Code="";
        await LoadResendDisplayAsync(challenge.Value,ct);
        return Page();
    }
}
