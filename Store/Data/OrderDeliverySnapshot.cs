using Store.Services;
using Store.Services.Payments;

namespace Store.Data;

// An immutable approved checkout amount; never reprice after reservation.
public sealed class OrderDeliverySnapshot
{
    private OrderDeliverySnapshot() { }
    public long OrderId { get; private set; }
    public long MethodId { get; private set; }
    public long AddressId { get; private set; }
    public string MethodTitle { get; private set; }="";
    public DeliveryMethodKind Kind { get; private set; }
    public string MethodRevision { get; private set; }="";
    public string AddressRevision { get; private set; }="";
    public string ProvinceKey { get; private set; }="";
    public string CityKey { get; private set; }="";
    public string? Instructions { get; private set; }
    public long GoodsIrr { get; private set; }
    public long DeliveryFeeIrr { get; private set; }
    public long PayableIrr { get; private set; }
    public DateTime QuoteIssuedUtc { get; private set; }
    public DateTime QuoteExpiresUtc { get; private set; }
    public DateTime CreatedUtc { get; private set; }
    public string ApprovalDigest { get; private set; }="";

    internal bool MatchesApproval(DeliveryCheckoutApproval a)=>MethodId==a.MethodId&&AddressId==a.AddressId&&MethodTitle==a.Title&&Kind==a.Kind&&
        MethodRevision==a.MethodRevision&&AddressRevision==a.AddressRevision&&ProvinceKey==a.ProvinceKey&&CityKey==a.CityKey&&
        Instructions==a.Instructions&&GoodsIrr==a.GoodsIrr&&DeliveryFeeIrr==a.FeeIrr&&PayableIrr==a.PayableIrr&&
        QuoteIssuedUtc.Ticks==a.IssuedUtc.Ticks&&QuoteExpiresUtc.Ticks==a.ExpiresUtc.Ticks;

    internal static OrderDeliverySnapshot Create(Order order,DeliveryCheckoutApproval approval,DateTime now,PaymentIntegrity? integrity=null)
    {
        if(order.IsRehearsal||order.Id<=0||order.CustomerId!=approval.CustomerId||order.OperationId!=approval.OperationId||
           order.Status!=OrderStatus.Reserved||order.SourceAddressId!=approval.AddressId||order.TotalIrr!=approval.GoodsIrr||
           order.PaymentReference is not null||now.Kind!=DateTimeKind.Utc||now<approval.IssuedUtc||now>=approval.ExpiresUtc)
            throw new InvalidOperationException("Frozen delivery snapshot requires a validated reserved order.");
        var snapshot=new OrderDeliverySnapshot
        {
            OrderId=order.Id,MethodId=approval.MethodId,AddressId=approval.AddressId,MethodTitle=approval.Title,Kind=approval.Kind,
            MethodRevision=approval.MethodRevision,AddressRevision=approval.AddressRevision,
            ProvinceKey=approval.ProvinceKey,CityKey=approval.CityKey,Instructions=approval.Instructions,
            GoodsIrr=approval.GoodsIrr,DeliveryFeeIrr=approval.FeeIrr,PayableIrr=approval.PayableIrr,
            QuoteIssuedUtc=approval.IssuedUtc,QuoteExpiresUtc=approval.ExpiresUtc,CreatedUtc=now,ApprovalDigest=approval.Digest()
        };
        if(FrozenOrderPayable.Resolve(order,snapshot)!=approval.PayableIrr)
            throw new InvalidOperationException("Frozen payable amount is invalid.");
        if(integrity is not null)snapshot.ApprovalDigest=integrity.SignOrder(order,snapshot);
        return snapshot;
    }
}
