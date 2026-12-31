using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

// Separate v3 purpose: legacy rehearsal v2 tokens can never authorize live-shaped orders.
internal sealed record DeliveryCheckoutApproval(long CustomerId,Guid OperationId,int ReservationMinutes,string CartSnapshot,
    long AddressId,string AddressRevision,long MethodId,string MethodRevision,string Title,DeliveryMethodKind Kind,
    string ProvinceKey,string CityKey,string? Instructions,long GoodsIrr,long FeeIrr,long PayableIrr,DateTime IssuedUtc,DateTime ExpiresUtc)
{
    internal string Digest()=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
    internal bool ValidAt(DateTime now)
    {
        if(CustomerId<=0||OperationId==Guid.Empty||ReservationMinutes is <1 or >OrderSettingsService.MaximumMinutes||
           CartSnapshot is not {Length:64}||!CartSnapshot.All(Uri.IsHexDigit)||AddressId<=0||MethodId<=0||
           !ValidRevision(AddressRevision)||!ValidRevision(MethodRevision)||Title is not {Length:>=2 and <=100}||
           ProvinceKey is not {Length:>=1 and <=100}||CityKey is not {Length:>=1 and <=100}||
           Kind is not (DeliveryMethodKind.FixedFee or DeliveryMethodKind.Pickup)||Instructions?.Length>300||
           Kind==DeliveryMethodKind.Pickup&&(FeeIrr!=0||string.IsNullOrWhiteSpace(Instructions))||
           GoodsIrr<=0||FeeIrr<0||!ZarinpalGateway.ValidAmount(PayableIrr)||
           IssuedUtc.Kind!=DateTimeKind.Utc||ExpiresUtc.Kind!=DateTimeKind.Utc||now<IssuedUtc||now>=ExpiresUtc||
           ExpiresUtc-IssuedUtc>TimeSpan.FromMinutes(15))return false;
        try{return checked(GoodsIrr+FeeIrr)==PayableIrr;}
        catch(OverflowException){return false;}
    }
    private static bool ValidRevision(string? value)
    {
        Span<byte> bytes=stackalloc byte[8];
        return value is {Length:12}&&Convert.TryFromBase64String(value,bytes,out var count)&&count==8&&Convert.ToBase64String(bytes)==value;
    }
    // A re-resolved quote has a fresh clock but must match every approved economic
    // and destination field. Original expiration is never extended.
    internal bool Matches(DeliveryPayableQuote current)
    {
        var i=current.Identity;
        return i.AddressId==AddressId&&i.AddressRevision==AddressRevision&&i.MethodId==MethodId&&
            i.Revision==MethodRevision&&i.Title==Title&&i.Kind==Kind&&i.ProvinceKey==ProvinceKey&&
            i.CityKey==CityKey&&i.Instructions==Instructions&&i.GoodsIrr==GoodsIrr&&
            current.FeeIrr==FeeIrr&&current.PayableIrr==PayableIrr;
    }
}

internal sealed class DeliveryCheckoutToken(IDataProtectionProvider protection)
{
    private ITimeLimitedDataProtector Protector=>protection.CreateProtector("Khatoon.OrderCheckout.v3.Delivery").ToTimeLimitedDataProtector();
    internal string? Create(long customerId,CartView cart,int reservationMinutes,DeliveryPayableQuote quote,DateTime now)
    {
        var i=quote.Identity;
        if(!cart.IsCustomer||cart.NeedsReview||cart.MergePending||cart.Amounts?.TotalIrr!=i.GoodsIrr||
           OrderCheckoutToken.Snapshot(cart) is not {} snapshot||i.AddressId is not long address||i.AddressRevision is not {} revision)
            return null;
        var approval=new DeliveryCheckoutApproval(customerId,Guid.NewGuid(),reservationMinutes,snapshot,address,revision,
            i.MethodId,i.Revision,i.Title,i.Kind,i.ProvinceKey,i.CityKey,i.Instructions,i.GoodsIrr,quote.FeeIrr,quote.PayableIrr,
            i.QuotedUtc,i.ExpiresUtc);
        if(!approval.ValidAt(now))return null;
        return Protector.Protect(JsonSerializer.Serialize(approval),new DateTimeOffset(approval.ExpiresUtc));
    }
    internal DeliveryCheckoutApproval? Read(string? token,long customerId,DateTime now)
    {
        if(string.IsNullOrEmpty(token)||token.Length>8192)return null;
        try
        {
            var value=JsonSerializer.Deserialize<DeliveryCheckoutApproval>(Protector.Unprotect(token,out _));
            return value is not null&&value.CustomerId==customerId&&value.ValidAt(now)?value:null;
        }
        catch(CryptographicException){return null;}
        catch(FormatException){return null;}
        catch(JsonException){return null;}
        catch(ArgumentException){return null;}
    }
}
