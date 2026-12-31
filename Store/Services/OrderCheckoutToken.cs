using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Store.Services;

internal sealed record CheckoutAttempt(long CustomerId,Guid OperationId,int ReservationMinutes,string Snapshot);
public sealed class OrderCheckoutToken(IDataProtectionProvider protection)
{
    private ITimeLimitedDataProtector Protector=>protection.CreateProtector("Khatoon.OrderCheckout.v1").ToTimeLimitedDataProtector();
    public string? Create(long customerId,CartView cart,int reservationMinutes)
    {
        var snapshot=CartPriceReview.Snapshot(cart,cart.Amounts);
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
                &&minutes>=1&&minutes<=OrderSettingsService.MaximumMinutes?new(id,operation,minutes,fields[3]):null;
        }
        catch(CryptographicException){return null;}
        catch(FormatException){return null;}
        catch(ArgumentException){return null;}
    }
}
