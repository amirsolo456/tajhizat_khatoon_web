using Microsoft.AspNetCore.DataProtection;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed class LiveCheckoutService
{
    private readonly DeliveryCheckoutFoundation foundation;
    public bool Enabled {get;}
    private readonly PaymentRuntime payment;
    private readonly CartSession cartSession;
    public bool AllowsCustomer(long id)=>payment.AllowsCustomer(id);
    public bool AllowsDelivery(long id,long methodId,string name)=>payment.AllowsDelivery(id,methodId,name);
    public async Task<bool> CanEnterAsync(HttpContext context)=>
        (await cartSession.OwnerAsync(context))?.CustomerId is long id&&AllowsCustomer(id);
    public LiveCheckoutService(KhatoonDbContext db,CartService cart,CartSession session,CartPriceReview prices,IDataProtectionProvider protection,
        OrderSettingsService settings,DeliveryQuoteService quotes,DeliveryMethodService delivery,InventoryService inventory,PaymentRuntime runtime)
    {
        Enabled=runtime.Initiation;payment=runtime;cartSession=session;
        var access=(ILivePaymentAccess)runtime;
        foundation=new(db,cart,session,prices,new DeliveryCheckoutToken(protection),settings,quotes,delivery,inventory,
            c=>runtime.Initiation&&access.Allows(c),
            (c,ct)=>ApprovedPricePolicy.MatchesAsync(c,runtime.ApprovedPricingDigest,ct),runtime.Integrity,runtime.AllowsCart,runtime.AllowsQuote);
    }
    public async Task<(DeliveryQuoteResult? Quote,string? Token)> PreviewAsync(HttpContext context,long addressId,long methodId,CancellationToken ct)
        =>await CanEnterAsync(context)?await foundation.PreviewAsync(context,addressId,methodId,ct):(null,null);
    public async Task<OrderResult> PlaceAsync(HttpContext context,string? token,CancellationToken ct)
        =>await CanEnterAsync(context)?await foundation.PlaceAsync(context,token,ct):new(OrderOutcome.Forbidden,"ثبت سفارش در دسترس نیست.");
}
