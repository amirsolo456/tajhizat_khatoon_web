using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Data;
using Store.Services;

namespace Store.Pages;

[Authorize(Policy="CustomerOnly")]
public sealed class CheckoutModel(OrderRehearsalPolicy policy,OrderService orders,CartService cart,CartPriceReview prices,
    OrderCheckoutToken tokens,CustomerAddressService addresses,OrderSettingsService settings,LiveCheckoutService live,DeliveryMethodService delivery) : PageModel
{
    public bool Live=>!policy.Enabled&&live.AllowsCustomer(Id);
    public IReadOnlyList<DeliveryMethodView> Methods {get;private set;}=[];
    public DeliveryQuoteResult? Quote {get;private set;}
    public string? LiveApproval {get;private set;}
    public string? LiveMessage {get;private set;}
    public long? SelectedAddress {get;private set;}
    public long? SelectedMethod {get;private set;}
    public CartView Cart {get;private set;}=new([],false,false);
    public IReadOnlyList<CustomerAddress> Addresses {get;private set;}=[];
    public int ReservationMinutes {get;private set;}
    public string? CheckoutToken {get;private set;}
    [TempData] public string? CartNotice {get;set;}
    private long Id=>long.TryParse(User.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,out var id)?id:0;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if(!policy.Enabled&&!Live)return NotFound();
        if(Id<=0||!await orders.ActiveCustomerAsync(Id,ct))return Forbid(CustomerPhoneAuth.Scheme);
        Cart=await cart.ReadAsync(HttpContext,ct);
        var price=prices.Observe(HttpContext,Cart);
        if(!price.CanReview||price.Changed||!Cart.IsCustomer)
        {CartNotice="ابتدا مبلغ، تعداد و موجودی سبد خرید را دوباره بررسی کنید.";return RedirectToPage("/Cart");}
        Addresses=await addresses.ListAsync(Id,ct);
        ReservationMinutes=(await settings.ReadAsync(ct)).Minutes;
        if(Live)Methods=(await delivery.ListAsync(ct)).Where(x=>x.IsEnabled&&live.AllowsDelivery(Id,x.Id,x.Name)).ToArray();
        else if(Addresses.Count>0)CheckoutToken=tokens.Create(Id,Cart,ReservationMinutes);
        return Page();
    }
    public async Task<IActionResult> OnPostQuoteAsync(long addressId,long methodId,CancellationToken ct)
    {
        if(!Live)return NotFound();
        if(!ModelState.IsValid||addressId<=0||methodId<=0)return BadRequest();
        var page=await OnGetAsync(ct);
        if(page is not PageResult)return page;
        SelectedAddress=addressId;SelectedMethod=methodId;
        if(!Addresses.Any(x=>x.Id==addressId)||!Methods.Any(x=>x.Id==methodId)){LiveMessage="روش یا آدرس انتخاب‌شده در دسترس نیست.";return Page();}
        var preview=await live.PreviewAsync(HttpContext,addressId,methodId,ct);
        Quote=preview.Quote;LiveApproval=preview.Token;
        if(Quote is DeliveryPayableQuote&&LiveApproval is null)LiveMessage="این مبلغ برای پرداخت آنلاین قابل ثبت نیست؛ اطلاعات سبد را بررسی کنید.";
        else if(Quote is DeliveryManualQuote)LiveMessage="هزینه حمل نیاز به استعلام دارد؛ هنوز امکان پرداخت نیست.";
        else if(Quote is not DeliveryPayableQuote)LiveMessage="شرایط یا هزینه ارسال برای این آدرس در دسترس نیست.";
        return Page();
    }
    public async Task<IActionResult> OnPostPlaceLiveAsync(string? approval,CancellationToken ct)
    {
        if(!Live)return NotFound();
        if(!ModelState.IsValid)return BadRequest();
        var result=await live.PlaceAsync(HttpContext,approval,ct);
        if(result.Outcome==OrderOutcome.Forbidden)return Forbid(CustomerPhoneAuth.Scheme);
        if(result.Outcome==OrderOutcome.NotFound)return NotFound();
        if(result.Outcome==OrderOutcome.Saved)return RedirectToPage("/OrderReceipt",new{number=result.Number});
        CartNotice=result.Message;return RedirectToPage("/Cart");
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
