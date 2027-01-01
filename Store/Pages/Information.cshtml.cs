using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages;

public sealed class InformationModel(PublicInformationService information):PageModel
{
    public PublicInformationView PageContent {get;private set;}=null!;
    public async Task<IActionResult> OnGetAsync(string? slug,CancellationToken ct)
    {
        // Withdrawal must take effect on the next request, including anonymous readers.
        Response.Headers.CacheControl="private, no-store";
        var definition=PublicInformationCatalog.Find(slug);
        if(definition is null||await information.ReadAsync(definition,true,ct) is not {} content)
        {Response.Headers["X-Robots-Tag"]="noindex";return NotFound();}
        PageContent=content;return Page();
    }
}
