using System.Security.Cryptography;
using System.Text.Json;
using Store.Data;

namespace Store.Services.Payments;

// This key is independent of the SQL database, merchant credential and cookie
// keyring. Never derive it from database data or auto-generate on app startup.
// Separate domain labels prevent substituting an order MAC for a provider MAC.
internal sealed class PaymentIntegrity
{
    private readonly byte[][] keys;
    private PaymentIntegrity(byte[][] keys)=>this.keys=keys;
    internal static PaymentIntegrity? FromConfiguration(IConfiguration configuration)
    {
        var current=configuration["Payments:Integrity:SigningKey"];
        var previous=configuration.GetSection("Payments:Integrity:PreviousSigningKeys").GetChildren().Select(x=>x.Value).ToArray();
        if(current is null&&previous.Length==0)return null;
        if(previous.Length>3||current is null)throw new InvalidOperationException("Invalid integrity key configuration.");
        try
        {
            var keys=new[]{current}.Concat(previous).Select(x=>Convert.FromBase64String(x??"")).ToArray();
            if(keys.Any(x=>x.Length!=32||x.All(b=>b==0))||keys.Select(x=>Convert.ToHexString(x)).Distinct().Count()!=keys.Length)
                throw new InvalidOperationException("Invalid integrity key configuration.");
            return new(keys);
        }
        catch(FormatException){throw new InvalidOperationException("Invalid integrity key configuration.");}
    }

    private static byte[] OrderDocument(Order order,OrderDeliverySnapshot s,IEnumerable<OrderItem> items)=>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            Domain="Khatoon.OrderIntegrity.v1",order.Id,order.CustomerId,order.CartId,order.OperationId,order.Number,order.IsRehearsal,
            order.SourceAddressId,order.AddressTitle,order.RecipientName,order.RecipientPhone,order.Province,order.City,
            order.AddressLine,order.Plaque,order.Unit,order.PostalCode,order.RetailIrr,order.TotalIrr,order.DiscountIrr,order.PremiumIrr,
            Created=order.CreatedUtc.Ticks,Expires=order.ExpiresUtc.Ticks,
            Items=items.OrderBy(i=>i.ProductVariantId).Select(i=>new{i.OrderId,i.ProductVariantId,i.ProductName,i.ProductSlug,i.Sku,
                i.VariantLabel,i.Quantity,i.RetailUnitIrr,i.UnitIrr,i.TotalIrr,i.DiscountIrr,i.PremiumIrr}).ToArray(),
            Snapshot=new{s.OrderId,s.MethodId,s.AddressId,s.MethodTitle,s.Kind,s.MethodRevision,s.AddressRevision,s.ProvinceKey,
                s.CityKey,s.Instructions,s.GoodsIrr,s.DeliveryFeeIrr,s.PayableIrr,Issued=s.QuoteIssuedUtc.Ticks,
                Expires=s.QuoteExpiresUtc.Ticks,Created=s.CreatedUtc.Ticks}
        });

    private static bool Consistent(Order o,IReadOnlyCollection<OrderItem> items)
    {
        if(o.IsRehearsal||items.Count==0||items.Count>CartService.MaximumLines||
           items.Any(i=>i.OrderId!=o.Id||i.ProductVariantId<=0)||items.Select(i=>i.ProductVariantId).Distinct().Count()!=items.Count)return false;
        var amounts=items.Select(i=>
        {
            var a=PricingService.CartLineAmounts(i.RetailUnitIrr,i.UnitIrr,i.Quantity);
            return a is not null&&a.TotalIrr==i.TotalIrr&&a.DiscountIrr==i.DiscountIrr&&a.PremiumIrr==i.PremiumIrr?a:null;
        });
        return PricingService.CartTotal(amounts) is {} total&&total.RetailIrr==o.RetailIrr&&total.TotalIrr==o.TotalIrr&&
            total.DiscountIrr==o.DiscountIrr&&total.PremiumIrr==o.PremiumIrr;
    }
    private string Signature(byte[] document)=>Convert.ToHexString(HMACSHA256.HashData(keys[0],document));
    private bool Verify(byte[] document,string? mac)
    {
        if(!ApprovedPricePolicy.ValidDigest(mac))return false;
        var expected=Convert.FromHexString(mac!);
        // No key identity is trusted from SQL. A small reviewed keyring supports
        // old immutable records until legitimate orders/evidence are archived.
        bool valid=false;
        foreach(var key in keys)valid|=CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key,document),expected);
        return valid;
    }
    internal string SignOrder(Order order,OrderDeliverySnapshot s)
    {
        if(!Consistent(order,order.Items.ToArray())||FrozenOrderPayable.Resolve(order,s) is null)
            throw new InvalidOperationException("Invalid order integrity input.");
        return Signature(OrderDocument(order,s,order.Items));
    }
    internal bool VerifyOrder(Order order,OrderDeliverySnapshot s,IReadOnlyCollection<OrderItem> items)=>
        Consistent(order,items)&&FrozenOrderPayable.Resolve(order,s) is not null&&Verify(OrderDocument(order,s,items),s.ApprovalDigest);

    private static byte[] RequestDocument(PaymentAttempt p,string orderMac)=>JsonSerializer.SerializeToUtf8Bytes(new
    {
        Domain="Khatoon.ProviderRequest.v1",p.Id,p.OrderId,p.Mode,p.MerchantVersion,p.Authority,p.AmountIrr,
        Created=p.CreatedUtc.Ticks,OrderMac=orderMac
    });
    internal string SignRequest(PaymentAttempt p,string orderMac,ZarinpalRequestResult reply)
    {
        if(p.State!=PaymentAttemptState.AuthorityReady||p.Mode is not (2 or 3)||p.MerchantVersion is not Guid version||version==Guid.Empty||
           !ApprovedPricePolicy.ValidDigest(orderMac)||reply.State!=ZarinpalRequestState.ReadyToRedirect||reply.ProviderCode!=100||
           reply.Authority!=p.Authority||!ZarinpalGateway.ValidAuthority((ZarinpalMode)p.Mode,p.Authority))
            throw new InvalidOperationException("Only a matching authenticated provider request may seal an authority.");
        return Signature(RequestDocument(p,orderMac));
    }
    internal bool VerifyRequest(PaymentAttempt p,string orderMac)=>p.Mode is 2 or 3&&p.MerchantVersion.HasValue&&
        ZarinpalGateway.ValidAuthority((ZarinpalMode)p.Mode,p.Authority)&&ApprovedPricePolicy.ValidDigest(orderMac)&&
        Verify(RequestDocument(p,orderMac),p.RequestIntegrityMac);

    private static byte[] ReceiptDocument(PaymentAttempt p,string orderMac)=>JsonSerializer.SerializeToUtf8Bytes(new
    {
        Domain="Khatoon.ProviderReceipt.v1",p.Id,p.OrderId,p.Mode,p.MerchantVersion,p.Authority,p.Reference,p.AmountIrr,
        Evidence=p.EvidenceUtc?.Ticks,p.VerificationClaims,RequestMac=p.RequestIntegrityMac,OrderMac=orderMac
    });
    private static bool ReceiptShape(PaymentAttempt p)=>p.Mode is 2 or 3&&p.State==PaymentAttemptState.ReceiptVerified&&
        p.MerchantVersion is Guid m&&m!=Guid.Empty&&p.Reference is >0&&p.EvidenceUtc.HasValue&&p.VerificationClaims>0&&
        ZarinpalGateway.ValidAuthority((ZarinpalMode)p.Mode,p.Authority);
    internal string SignReceipt(PaymentAttempt p,string orderMac,ZarinpalVerifyResult reply)
    {
        if(!ReceiptShape(p)||!VerifyRequest(p,orderMac)||reply.State!=ZarinpalVerifyState.Verified||
           reply.ProviderCode!=100||reply.Reference!=p.Reference||reply.VerifiedAmountIrr!=p.AmountIrr)
            throw new InvalidOperationException("Only a matching authenticated provider reply may seal a receipt.");
        return Signature(ReceiptDocument(p,orderMac));
    }
    internal bool VerifyReceipt(PaymentAttempt p,string orderMac)=>ReceiptShape(p)&&VerifyRequest(p,orderMac)&&
        Verify(ReceiptDocument(p,orderMac),p.ReceiptIntegrityMac);
}
