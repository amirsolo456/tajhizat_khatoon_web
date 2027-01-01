using Store.Data;

namespace Store.Services.Payments;

// Initial real bank connectivity is explicitly limited to the approved owner,
// one hidden test product and an exact zero-fee pickup method. Public checkout
// requires a separate protected approval, never falls back from an invalid pilot.
internal sealed record PaymentPilot(long CustomerId,long VariantId,string ProductSlug,long DeliveryMethodId)
{
    internal const string Prefix="khatoon-payment-test-";
    internal const long UnitIrr=10000;
    internal const int MaximumQuantity=3;
    internal const string DeliveryPrefix="تست پرداخت خاتون - ";
    internal static bool IsTestDelivery(string? name)=>name?.StartsWith(DeliveryPrefix,StringComparison.Ordinal)==true;
    internal static bool IsTestSlug(string? slug)=>slug?.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase)==true;
    internal static PaymentPilot? Read(IConfiguration config)
    {
        var section=config.GetSection("Payments:Pilot");
        if(!section.GetChildren().Any())return null;
        var slug=section["ProductSlug"];
        if(!long.TryParse(section["CustomerId"],out var customer)||customer<=0||
           !long.TryParse(section["VariantId"],out var variant)||variant<=0||
           !long.TryParse(section["DeliveryMethodId"],out var delivery)||delivery<=0||
           !IsTestSlug(slug)||slug!.Length<=Prefix.Length||slug.Length>100||
           !slug.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw new InvalidOperationException("Incomplete restricted pilot configuration.");
        return new(customer,variant,slug,delivery);
    }
    internal bool Visible(long? owner,string slug)=>owner==CustomerId&&slug==ProductSlug;
    internal bool AllowsCart(long owner,CartView cart)=>owner==CustomerId&&cart.Lines.Count==1&&
        cart.Lines[0] is {} line&&line.Slug==ProductSlug&&line.VariantId==VariantId&&line.Quantity is >=1 and <=MaximumQuantity&&
        line.UnitIrr==UnitIrr&&line.RetailIrr==UnitIrr;
    internal bool AllowsQuote(long owner,DeliveryPayableQuote quote)=>owner==CustomerId&&quote.Identity.MethodId==DeliveryMethodId&&
        IsTestDelivery(quote.Identity.Title)&&quote.Identity.Kind==DeliveryMethodKind.Pickup&&quote.FeeIrr==0&&quote.PayableIrr==quote.Identity.GoodsIrr;
    internal bool AllowsOrder(long owner,Order order,OrderDeliverySnapshot? snapshot)=>owner==CustomerId&&order.CustomerId==owner&&
        order.Items.Count==1&&order.Items.Single() is {} item&&item.ProductVariantId==VariantId&&item.ProductSlug==ProductSlug&&
        item.Quantity is >=1 and <=MaximumQuantity&&item.UnitIrr==UnitIrr&&item.RetailUnitIrr==UnitIrr&&
        snapshot is not null&&snapshot.MethodId==DeliveryMethodId&&IsTestDelivery(snapshot.MethodTitle)&&snapshot.Kind==DeliveryMethodKind.Pickup&&snapshot.DeliveryFeeIrr==0&&
        snapshot.PayableIrr==order.TotalIrr;
}
