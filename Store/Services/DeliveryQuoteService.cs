using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

// A config quote, NOT a payment or order. Future checkout must bind the owned
// address and exact revision, re-resolve under DeliveryMethodService.LockAsync,
// then freeze the approved amount before any provider request.
public abstract record DeliveryQuoteResult;
public enum DeliveryQuoteFailure { InvalidAddress, InvalidAmount, Unavailable, OutsideCoverage, InvalidConfiguration, AmountOverflow }
public sealed record DeliveryUnavailable(DeliveryQuoteFailure Reason,long? MethodId=null,string? Title=null):DeliveryQuoteResult;
public sealed record DeliveryQuoteIdentity(long MethodId,string Title,DeliveryMethodKind Kind,string Revision,string ProvinceKey,string CityKey,
    long GoodsIrr,long? AddressId,string? AddressRevision,string? Instructions,DateTime QuotedUtc,DateTime ExpiresUtc);
public sealed record DeliveryManualQuote(DeliveryQuoteIdentity Identity):DeliveryQuoteResult;
public sealed record DeliveryPayableQuote(DeliveryQuoteIdentity Identity,long FeeIrr,long PayableIrr):DeliveryQuoteResult;

public sealed class DeliveryQuoteService(KhatoonDbContext db)
{
    public async Task<DeliveryQuoteResult> ResolveOwnedAddressAsync(long customerId,long addressId,long methodId,long goodsIrr,CancellationToken ct)
    {
        if(goodsIrr<=0)return new DeliveryUnavailable(DeliveryQuoteFailure.InvalidAmount);
        if(customerId<=0||addressId<=0||methodId<=0)return new DeliveryUnavailable(DeliveryQuoteFailure.InvalidAddress);
        var address=await db.CustomerAddresses.AsNoTracking()
            .Where(a=>a.Id==addressId&&a.CustomerId==customerId&&a.Customer.IsActive)
            .Select(a=>new {a.Id,a.Province,a.City,a.RowVersion}).SingleOrDefaultAsync(ct);
        if(address is null||DeliveryRules.DestinationPart(address.Province) is not {} province||DeliveryRules.DestinationPart(address.City) is not {} city)
            return new DeliveryUnavailable(DeliveryQuoteFailure.InvalidAddress);
        var row=await db.DeliveryMethods.AsNoTracking().Include(x=>x.Coverage).SingleOrDefaultAsync(x=>x.Id==methodId&&x.IsEnabled,ct);
        if(row is null)return new DeliveryUnavailable(DeliveryQuoteFailure.Unavailable);
        if(!DeliveryRules.Covers(row,province.Key,city.Key))return new DeliveryUnavailable(DeliveryQuoteFailure.OutsideCoverage);
        return Quote(row,province.Key,city.Key,goodsIrr,address.Id,Convert.ToBase64String(address.RowVersion));
    }
    // Admin-only dry run; no saved address, order, reservation, payment or carrier
    // request. An address-less identity must never be treated as a checkout quote.
    public async Task<IReadOnlyList<DeliveryQuoteResult>> PreviewDestinationAsync(string? provinceName,string? cityName,long goodsIrr,CancellationToken ct)
    {
        if(goodsIrr<=0||DeliveryRules.DestinationPart(provinceName) is not {} province||
            DeliveryRules.DestinationPart(cityName) is not {} city)return [];
        var rows=await db.DeliveryMethods.AsNoTracking().Include(x=>x.Coverage).Where(x=>x.IsEnabled)
            .OrderBy(x=>x.SortOrder).ThenBy(x=>x.Id).Take(DeliveryRules.MaximumMethods).ToListAsync(ct);
        return rows.Where(row=>DeliveryRules.Covers(row,province.Key,city.Key))
            .Select(row=>Quote(row,province.Key,city.Key,goodsIrr,null,null)).ToArray();
    }
    private static DeliveryQuoteResult Quote(DeliveryMethod row,string province,string city,long goodsIrr,long? addressId,string? addressRevision)
    {
        if(!DeliveryRules.ValidFee(row.Kind,row.FeeIrr,row.ZeroFeeConfirmed)||row.Kind==DeliveryMethodKind.Pickup&&string.IsNullOrWhiteSpace(row.Instructions))
            return new DeliveryUnavailable(DeliveryQuoteFailure.InvalidConfiguration,row.Id,row.Name);
        var now=DateTime.UtcNow;
        var identity=new DeliveryQuoteIdentity(row.Id,row.Name,row.Kind,Convert.ToBase64String(row.RowVersion),province,city,goodsIrr,
            addressId,addressRevision,row.Instructions,now,now.AddMinutes(15));
        if(row.Kind==DeliveryMethodKind.ManualQuote)return new DeliveryManualQuote(identity);
        try{return new DeliveryPayableQuote(identity,row.FeeIrr!.Value,checked(goodsIrr+row.FeeIrr.Value));}
        catch(OverflowException){return new DeliveryUnavailable(DeliveryQuoteFailure.AmountOverflow,row.Id,row.Name);}
    }
}
