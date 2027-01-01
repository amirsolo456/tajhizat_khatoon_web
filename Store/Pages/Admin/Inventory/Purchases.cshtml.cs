using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;
using Store.Services;

namespace Store.Pages.Admin.Inventory;

public sealed class PurchasesModel(StockPurchaseService purchases,InventoryQueryService queries):PageModel
{
    [BindProperty] public StockPurchaseInput Input { get; set; } = new();
    [BindProperty] public string? Query { get; set; }
    [BindProperty] public long? VariantId { get; set; }
    [BindProperty] public long? WarehouseId { get; set; }
    [TempData] public string? Notice { get; set; }
    public IReadOnlyList<InventoryVariantOption> Variants { get; private set; } = [];
    public IReadOnlyList<InventoryWarehouseOption> Warehouses { get; private set; } = [];
    public IReadOnlyList<StockPurchaseReceipt> Recent { get; private set; } = [];
    public IReadOnlyList<StockPurchasePair?> Pairs { get; private set; } = [];
    public StockPurchaseReceipt? Receipt { get; private set; }

    private async Task Load(CancellationToken ct)
    {
        var editor=await queries.EditorAsync(Query,null,null,ct);
        Variants=editor?.Variants.Where(x=>!x.Archived).ToArray()??[];
        Warehouses=editor?.Warehouses.Where(x=>x.Active&&!x.Archived).ToArray()??[];
        var pairs=new List<StockPurchasePair?>();
        foreach(var line in Input.Lines.Take(50))pairs.Add(await purchases.PairAsync(line.VariantId,line.WarehouseId,ct));
        Pairs=pairs;
        Recent=await purchases.RecentAsync(ct);
    }
    public async Task<IActionResult> OnGetAsync(Guid? receipt,CancellationToken ct)
    {
        if(receipt is {} id){Receipt=await purchases.FindAsync(id,ct);if(Receipt is null)return NotFound();}
        Input=new(){OperationId=Guid.NewGuid(),PurchaseDate=DateTime.UtcNow.AddMinutes(210).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)};
        await Load(ct);return Page();
    }
    private bool ValidDraft()=>Input.OperationId!=Guid.Empty&&Input.Lines.Count<=50;
    public async Task<IActionResult> OnPostSearchAsync(CancellationToken ct)
    {
        if(!ValidDraft())return BadRequest();
        await Load(ct);return Page();
    }
    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if(!ValidDraft())return BadRequest();
        if(Input.Lines.Count>=50)ModelState.AddModelError("","حداکثر ۵۰ سطر ثبت کنید.");
        else if(VariantId is not {} v||WarehouseId is not {} w)ModelState.AddModelError("","کالا و انبار را انتخاب کنید.");
        else if(Input.Lines.Any(l=>l.VariantId==v&&l.WarehouseId==w))ModelState.AddModelError("","این کالا و انبار قبلاً در فاکتور است.");
        else if(await purchases.PairAsync(v,w,ct) is not {Eligible:true} pair)ModelState.AddModelError("","کالا یا انبار برای ورود معتبر نیست.");
        else { Input.Lines.Add(new(){VariantId=v,WarehouseId=w,ExpectedVersion=pair.Version});ModelState.Clear(); }
        await Load(ct);return Page();
    }
    public async Task<IActionResult> OnPostRemoveAsync(int row,CancellationToken ct)
    {
        if(!ValidDraft()||row<0||row>=Input.Lines.Count)return BadRequest();
        Input.Lines.RemoveAt(row);ModelState.Clear();await Load(ct);return Page();
    }
    public async Task<IActionResult> OnPostPostAsync(CancellationToken ct)
    {
        if(!ValidDraft())return BadRequest();
        if(ModelState.IsValid)
        {
            var result=await purchases.PostAsync(Input,User.FindFirstValue(ClaimTypes.NameIdentifier),ct);
            if(result.Succeeded){Notice=result.Message;return RedirectToPage(new{receipt=result.OperationId});}
            ModelState.AddModelError("",result.Message);
        }
        await Load(ct);return Page();
    }
    public string Toman(long irr)=>(irr/10m).ToString("N0",CultureInfo.InvariantCulture);
}
