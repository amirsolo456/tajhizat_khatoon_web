using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Orders;

public sealed class IndexModel(OrderAdminService orders) : PageModel
{
    [BindProperty(SupportsGet=true,Name="q")]public string? Query {get;set;}
    [BindProperty(SupportsGet=true,Name="status")]public string? Status {get;set;}
    [BindProperty(SupportsGet=true,Name="kind")]public string? Kind {get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber {get;set;}=1;
    public AdminOrderPage Listing {get;private set;}=new([],1,1,0);
    public async Task OnGetAsync(CancellationToken ct)
    {
        Query=OrderAdminService.NormalizeQuery(Query);Status=OrderAdminService.NormalizeStatus(Status);Kind=OrderAdminService.NormalizeKind(Kind);
        Listing=await orders.ListAsync(Query,Status,Kind,PageNumber,ct);PageNumber=Listing.Page;
    }
}
