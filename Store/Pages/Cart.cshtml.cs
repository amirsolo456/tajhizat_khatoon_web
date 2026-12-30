using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages;

public sealed class CartModel(CartService cart,CartSession session,ICatalog catalog) : PageModel
{
    public CartView Cart {get;private set;}=new([],false,false);
    [TempData] public string? CartNotice {get;set;}
    public async Task OnGetAsync(CancellationToken ct)=>Cart=await cart.ReadAsync(HttpContext,ct);
    private async Task<IActionResult> Change(CartChange change,long variantId,int quantity,CancellationToken ct,string? productSlug=null)
    {
        if(!ModelState.IsValid){CartNotice="تعداد یا تنوع محصول معتبر نیست.";return RedirectToPage();}
        var result=await cart.ChangeAsync(HttpContext,change,variantId,quantity,ct,productSlug);
        CartNotice=result.Message;return RedirectToPage();
    }
    public Task<IActionResult> OnPostAddAsync(long variantId,int quantity,string? productSlug,CancellationToken ct)
        =>Change(CartChange.Add,variantId,quantity,ct,productSlug);
    public Task<IActionResult> OnPostSetAsync(long variantId,int quantity,CancellationToken ct)=>Change(CartChange.Set,variantId,quantity,ct);
    public Task<IActionResult> OnPostIncreaseAsync(long variantId,CancellationToken ct)=>Change(CartChange.Increase,variantId,1,ct);
    public Task<IActionResult> OnPostDecreaseAsync(long variantId,CancellationToken ct)=>Change(CartChange.Decrease,variantId,1,ct);
    public Task<IActionResult> OnPostRemoveAsync(long variantId,CancellationToken ct)=>Change(CartChange.Remove,variantId,0,ct);
    public async Task<IActionResult> OnPostQuoteAsync(long variantId,int quantity,string? productSlug,CancellationToken ct)
    {
        if(!ModelState.IsValid||string.IsNullOrWhiteSpace(productSlug)||quantity<1)return BadRequest();
        var product=await catalog.FindAsync(productSlug,ct);
        if(product is null||product.Variants?.Any(v=>v.Id==variantId)!=true)return NotFound();
        // Existing GET quote remains canonical; POST keeps the antiforgery token out of URL histories.
        return RedirectToPage("/Product",new{slug=product.Slug,variantId,quantity});
    }
    public async Task<IActionResult> OnPostMergeAsync(CancellationToken ct)
    {
        var owner=await session.OwnerAsync(HttpContext);
        if(owner?.CustomerId is not long id)return RedirectToPage("/Customer/Login");
        var result=await cart.MergeGuestAsync(HttpContext,id,ct);CartNotice=result.Message;return RedirectToPage();
    }
}
