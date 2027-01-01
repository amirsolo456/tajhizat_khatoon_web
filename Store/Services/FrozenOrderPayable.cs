using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

// Future live gateway initiation, verification and order application all use this
// exact frozen value; no mutable shipping rule or client amount may be consulted.
internal static class FrozenOrderPayable
{
    internal static long? Resolve(Order order,OrderDeliverySnapshot? snapshot)
    {
        if(order.IsRehearsal||snapshot is null||snapshot.OrderId!=order.Id||snapshot.AddressId!=order.SourceAddressId||
            snapshot.MethodId<=0||snapshot.GoodsIrr!=order.TotalIrr||snapshot.GoodsIrr<=0||snapshot.DeliveryFeeIrr<0||
            snapshot.Kind is not (DeliveryMethodKind.FixedFee or DeliveryMethodKind.Pickup)||
            snapshot.Kind==DeliveryMethodKind.Pickup&&(snapshot.DeliveryFeeIrr!=0||string.IsNullOrWhiteSpace(snapshot.Instructions))||
            snapshot.QuoteIssuedUtc>snapshot.CreatedUtc||snapshot.CreatedUtc>=snapshot.QuoteExpiresUtc||
            snapshot.QuoteExpiresUtc-snapshot.QuoteIssuedUtc>TimeSpan.FromMinutes(15)||
            DeliveryRules.DestinationPart(order.Province)?.Key!=snapshot.ProvinceKey||
            DeliveryRules.DestinationPart(order.City)?.Key!=snapshot.CityKey)
            return null;
        try
        {
            var value=checked(snapshot.GoodsIrr+snapshot.DeliveryFeeIrr);
            return value==snapshot.PayableIrr&&ZarinpalGateway.ValidAmount(value)?value:null;
        }
        catch(OverflowException){return null;}
    }
    internal static async Task<long?> ReadAsync(KhatoonDbContext db,Order order,CancellationToken ct,PaymentIntegrity? integrity=null)
    {
        var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==order.Id,ct);
        return await VerifiedAmountAsync(db,order,snapshot,ct,integrity);
    }

    internal static async Task<long?> VerifiedAmountAsync(KhatoonDbContext db,Order order,OrderDeliverySnapshot? snapshot,CancellationToken ct,PaymentIntegrity? integrity)
    {
        var amount=Resolve(order,snapshot);
        if(amount is null||integrity is null)return amount;
        var items=await db.OrderItems.AsNoTracking().Where(i=>i.OrderId==order.Id).ToArrayAsync(ct);
        return snapshot is not null&&integrity.VerifyOrder(order,snapshot,items)?amount:null;
    }
}
