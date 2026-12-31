using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;
using Store.Services;

namespace Store.Pages;

[Authorize(Policy="CustomerOnly")]
public sealed class CheckoutModel(OrderRehearsalPolicy policy,OrderService orders,CartService cart,CartPriceReview prices,
    OrderCheckoutToken tokens,CustomerAddressService addresses,OrderSettingsService settings) : PageModel
{
    public CartView Cart {get;private set;}=new([],false,false);
    public IReadOnlyList<CustomerAddress> Addresses {get;private set;}=[];
    public int ReservationMinutes {get;private set;}
    public string? CheckoutToken {get;private set;}
    [TempData] public string? CartNotice {get;set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if(!policy.Enabled)return NotFound();
        if(Id<=0||!await orders.ActiveCustomerAsync(Id,ct))return Forbid(CustomerPhoneAuth.Scheme);
        Cart=await cart.ReadAsync(HttpContext,ct);
        var price=prices.Observe(HttpContext,Cart);
        if(!price.CanReview||price.Changed||!Cart.IsCustomer)
        {CartNotice="ابتدا مبلغ، تعداد و موجودی سبد خرید را دوباره بررسی کنید.";return RedirectToPage("/Cart");}
        Addresses=await addresses.ListAsync(Id,ct);
        ReservationMinutes=(await settings.ReadAsync(ct)).Minutes;
        if(Addresses.Count>0)CheckoutToken=tokens.Create(Id,Cart,ReservationMinutes);
        return Page();
    }
    public async Task<IActionResult> OnPostPlaceAsync(string? checkoutToken,string? addressKey,CancellationToken ct)
    {
        if(!policy.Enabled)return NotFound();
        if(!ModelState.IsValid)return BadRequest();
        var result=await orders.PlaceAsync(HttpContext,checkoutToken,addressKey,ct);
        if(result.Outcome==OrderOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        if(result.Outcome==OrderOutcome.NotFound)return NotFound();
        if(result.Outcome==OrderOutcome.Saved)return RedirectToPage("/OrderReceipt",new{number=result.Number});
        CartNotice=result.Message;return RedirectToPage("/Cart");
    }
}
