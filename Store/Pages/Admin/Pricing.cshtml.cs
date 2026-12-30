using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin;
public sealed class PricingModel(VariantAdminService service):PageModel
{
    [BindProperty(SupportsGet=true,Name="q")]public string? Query{get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber{get;set;}=1;
    public PricingOptionPage Listing{get;private set;}=null!;
    public async Task OnGetAsync(CancellationToken ct){Listing=await service.SearchPricingAsync(Query,PageNumber,ct);PageNumber=Listing.Page;}
}
