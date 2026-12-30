using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;
namespace Store.Pages.Admin.Inventory;
public sealed class AdjustModel(InventoryQueryService queries,InventoryService inventory):PageModel
{
    [BindProperty(SupportsGet=true)]public long? VariantId{get;set;}
    [BindProperty(SupportsGet=true)]public long? WarehouseId{get;set;}
    [BindProperty(SupportsGet=true,Name="q")]public string? Query{get;set;}
    [BindProperty]public InventoryAdjustment Input{get;set;}=new();
    [TempData]public string? Notice{get;set;}
    public AdjustmentEditor Editor{get;private set;}=null!;
    private async Task<bool> Load(CancellationToken ct){var e=await queries.EditorAsync(Query,VariantId,WarehouseId,ct);if(e is null)return false;Editor=e;return true;}
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {if(!await Load(ct))return NotFound();Input=new(){OperationId=Guid.NewGuid(),ExpectedVersion=Editor.Stock?.Version};return Page();}
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if(!VariantId.HasValue||!WarehouseId.HasValue)return BadRequest();
        if(ModelState.IsValid){var result=await inventory.ApplyAsync(VariantId.Value,WarehouseId.Value,Input,User.FindFirstValue(ClaimTypes.NameIdentifier)??"",ct);if(result.Succeeded){Notice=result.Message;return RedirectToPage(new{variantId=VariantId,warehouseId=WarehouseId});}ModelState.AddModelError("",result.Message);}
        if(!await Load(ct))return NotFound();return Page();
    }
}
