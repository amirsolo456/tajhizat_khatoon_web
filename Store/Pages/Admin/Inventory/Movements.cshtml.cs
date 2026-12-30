using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Inventory;
public sealed class MovementsModel(InventoryQueryService inventory):PageModel
{
    [BindProperty(SupportsGet=true,Name="q")]public string? Query{get;set;}
    [BindProperty(SupportsGet=true)]public long? WarehouseId{get;set;}
    [BindProperty(SupportsGet=true)]public string? Kind{get;set;}
    [BindProperty(SupportsGet=true,Name="p")]public int PageNumber{get;set;}=1;
    public InventoryPage<MovementRow> Listing{get;private set;}=new([],1,1);public IReadOnlyList<InventoryWarehouseOption> Warehouses{get;private set;}=[];
    public async Task OnGetAsync(CancellationToken ct){Listing=await inventory.MovementsAsync(Query,WarehouseId,Kind,PageNumber,ct);PageNumber=Listing.Page;Warehouses=await inventory.WarehousesAsync(ct);}
}
