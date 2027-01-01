using Microsoft.AspNetCore.DataProtection;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed class LiveCheckoutService
{
    private readonly DeliveryCheckoutFoundation foundation;
    public bool Enabled {get;}
    public LiveCheckoutService(KhatoonDbContext db,CartService cart,CartSession session,CartPriceReview prices,IDataProtectionProvider protection,
        OrderSettingsService settings,DeliveryQuoteService quotes,DeliveryMethodService delivery,InventoryService inventory,PaymentRuntime runtime)
    {
        Enabled=runtime.Initiation;
        var access=(ILivePaymentAccess)runtime;
        foundation=new(db,cart,session,prices,new DeliveryCheckoutToken(protection),settings,quotes,delivery,inventory,
            c=>runtime.Initiation&&access.Allows(c),
            (c,ct)=>ApprovedPricePolicy.MatchesAsync(c,runtime.ApprovedPricingDigest,ct),runtime.Integrity);
    }
    public Task<(DeliveryQuoteResult? Quote,string? Token)> PreviewAsync(HttpContext context,long addressId,long methodId,CancellationToken ct)
        =>foundation.PreviewAsync(context,addressId,methodId,ct);
    public Task<OrderResult> PlaceAsync(HttpContext context,string? token,CancellationToken ct)
        =>foundation.PlaceAsync(context,token,ct);
}
