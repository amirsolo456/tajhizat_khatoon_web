using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Store.Services;

internal sealed record CheckoutAttempt(long CustomerId,Guid OperationId,int ReservationMinutes,string Snapshot);
public sealed class OrderCheckoutToken(IDataProtectionProvider protection)
{
    private ITimeLimitedDataProtector Protector=>protection.CreateProtector("Khatoon.OrderCheckout.v2").ToTimeLimitedDataProtector();
    // Distinct from the browser price baseline: a checkout review is tied to
    // the cart generation and the exact product/SKU labels shown to the customer.
    // Rebuilding an identical cart after an order cannot revive an older attempt.
    internal static string? Snapshot(CartView cart)
    {
        var price=CartPriceReview.Snapshot(cart,cart.Amounts);
        if(price is null||cart.Revision is not {Length:12})return null;
        var payload=JsonSerializer.SerializeToUtf8Bytes(new{
            Price=price,cart.Revision,Lines=cart.Lines.OrderBy(x=>x.VariantId)
                .Select(x=>new{x.VariantId,x.Name,x.Slug,x.Sku,x.VariantLabel})
        });
        return Convert.ToHexString(SHA256.HashData(payload));
    }
    public string? Create(long customerId,CartView cart,int reservationMinutes)
    {
        var snapshot=Snapshot(cart);
        if(reservationMinutes is <1 or >OrderSettingsService.MaximumMinutes||customerId<=0||snapshot is null||!cart.IsCustomer||cart.NeedsReview||cart.MergePending)return null;
        return Protector.Protect(customerId.ToString(CultureInfo.InvariantCulture)+"|"+Guid.NewGuid().ToString("N")+"|"+reservationMinutes.ToString(CultureInfo.InvariantCulture)+"|"+snapshot,TimeSpan.FromMinutes(15));
    }
    internal CheckoutAttempt? Read(string? token,long customerId)
    {
        if(string.IsNullOrEmpty(token)||token.Length>1024)return null;
        try
        {
            var fields=Protector.Unprotect(token,out _).Split('|',4);
            return fields.Length==4&&long.TryParse(fields[0],NumberStyles.None,CultureInfo.InvariantCulture,out var id)&&id==customerId
                &&Guid.TryParseExact(fields[1],"N",out var operation)&&operation!=Guid.Empty&&int.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out var minutes)
                &&minutes>=1&&minutes<=OrderSettingsService.MaximumMinutes&&fields[3].Length==64&&fields[3].All(Uri.IsHexDigit)?new(id,operation,minutes,fields[3]):null;
        }
        catch(CryptographicException){return null;}
        catch(FormatException){return null;}
        catch(ArgumentException){return null;}
    }
}
