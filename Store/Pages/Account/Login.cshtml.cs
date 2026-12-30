using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;

namespace Store.Pages.Account;

public sealed class LoginModel(SignInManager<AdminUser> signInManager) : PageModel
{
    [BindProperty] public LoginInput Input { get; set; } = new();
    public void OnGet() { }
    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        if (!ModelState.IsValid) return Page();
        var result = await signInManager.PasswordSignInAsync(Input.Email, Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded) return LocalRedirect(string.IsNullOrWhiteSpace(returnUrl) ? "/admin" : returnUrl);
        ModelState.AddModelError(string.Empty, result.IsLockedOut ? "حساب موقتاً قفل شده است." : "ایمیل یا رمز عبور صحیح نیست.");
        return Page();
    }
    public sealed class LoginInput { [Required, EmailAddress] public string Email { get; set; } = ""; [Required, DataType(DataType.Password)] public string Password { get; set; } = ""; public bool RememberMe { get; set; } }
}
