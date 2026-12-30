using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Store.Data;

namespace Store.Pages.Account;

[EnableRateLimiting("admin-login")]
public sealed class LoginModel(SignInManager<AdminUser> signInManager) : PageModel
{
    [BindProperty] public LoginInput Input { get; set; } = new();
    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        if (!ModelState.IsValid) return Page();
        var result = await signInManager.PasswordSignInAsync(
            Input.Email.Trim(), Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
            return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/admin");

        ModelState.AddModelError(string.Empty, "ورود ناموفق بود. اطلاعات ورود را بررسی کنید یا بعداً دوباره تلاش کنید.");
        return Page();
    }

    public sealed class LoginInput
    {
        [Required(ErrorMessage="ایمیل ضروری است."), EmailAddress(ErrorMessage="ایمیل معتبر نیست."), StringLength(256,ErrorMessage="ایمیل بیش از حد طولانی است.")] public string Email { get; set; } = "";
        [Required(ErrorMessage="رمز عبور ضروری است."), DataType(DataType.Password), StringLength(1024,ErrorMessage="رمز عبور بیش از حد طولانی است.")] public string Password { get; set; } = "";
        public bool RememberMe { get; set; }
    }
}
