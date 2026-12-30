using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Customer;
[Authorize(Policy="CustomerOnly")]
public sealed class LogoutModel : PageModel
{
    public IActionResult OnGet()=>RedirectToPage("/Customer/Index");
    public async Task<IActionResult> OnPostAsync()
    {
        await HttpContext.SignOutAsync(CustomerPhoneAuth.Scheme);
        return RedirectToPage("/Customer/Login");
    }
}
