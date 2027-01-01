using Store.Data;

namespace Store.Services;

// All monetary values are integer IRR; a premium is distinct from a positive discount.
public sealed record CartAmounts(long RetailIrr,long TotalIrr,long DiscountIrr,long PremiumIrr);

public sealed class PricingService
{
    public long ToIrr(long toman) => CatalogRules.TomanToIrr(toman);
    // Exactly one tenth of a Toman is one IRR; do not silently round legacy rial prices.
    public static long PositiveIrr(decimal toman)
    {
        if(toman<=0||toman>long.MaxValue/10m)throw new ArgumentOutOfRangeException(nameof(toman));
        var irr=toman*10m;
        if(irr!=decimal.Truncate(irr))throw new ArgumentOutOfRangeException(nameof(toman));
        return checked((long)irr);
    }
    public static bool IsCurrent(PriceTier tier,DateTime nowUtc)=>tier.IsActive&&!tier.IsArchived&&tier.PriceIrr>0&&tier.MinimumQuantity>0
        &&(tier.MaximumQuantity is null||tier.MaximumQuantity>=tier.MinimumQuantity)
        &&(tier.ValidFromUtc is null||tier.ValidFromUtc<=nowUtc)&&(tier.ValidToUtc is null||tier.ValidToUtc>=nowUtc);
    public static IReadOnlyList<PriceTierInfo> EffectiveTiers(ProductVariant variant,DateTime nowUtc)=>variant.PriceTiers.Where(x=>IsCurrent(x,nowUtc))
        .OrderBy(x=>x.MinimumQuantity).ThenBy(x=>x.Id).Select(x=>new PriceTierInfo(x.MinimumQuantity,x.MaximumQuantity,x.PriceIrr)).ToList();
    public long SelectPriceIrr(ProductVariant variant,int quantity,DateTime? nowUtc=null)=>SelectPriceIrr(variant.RetailPriceIrr,EffectiveTiers(variant,nowUtc??DateTime.UtcNow),quantity);
    public static long SelectPriceIrr(long retailIrr,IEnumerable<PriceTierInfo> tiers,int quantity)
    {
        if(quantity<1)throw new ArgumentOutOfRangeException(nameof(quantity));
        return tiers.Where(x=>x.Irr>0&&x.MinimumQuantity<=quantity&&(x.MaximumQuantity is null||quantity<=x.MaximumQuantity))
            .OrderByDescending(x=>x.MinimumQuantity).ThenBy(x=>x.Irr).Select(x=>(long?)x.Irr).FirstOrDefault()??retailIrr;
    }
    public static PriceQuote Quote(CatalogVariantInfo variant,int quantity)
    {
        if(variant.MinimumOrderQuantity<1||quantity<variant.MinimumOrderQuantity)throw new ArgumentOutOfRangeException(nameof(quantity));
        var unit=SelectPriceIrr(variant.RetailIrr,variant.Tiers,quantity);
        return new(variant.Id,variant.Sku,quantity,unit,checked(unit*quantity),variant.AvailableQuantity,variant.MinimumOrderQuantity);
    }
    public static CartAmounts? CartLineAmounts(long? retailIrr,long? unitIrr,int quantity)
    {
        if(retailIrr is not long retail||unitIrr is not long unit||retail<=0||unit<=0||quantity<=0)return null;
        try
        {
            var regular=checked(retail*quantity);var actual=checked(unit*quantity);
            return new(regular,actual,regular>actual?regular-actual:0,actual>regular?actual-regular:0);
        }
        catch(OverflowException){return null;}
    }
    // Never present a partial total as the cart price. A single unpriced or overflowing line invalidates the aggregate.
    public static CartAmounts? CartTotal(IEnumerable<CartAmounts?> lines)
    {
        long retail=0,total=0,discount=0,premium=0;var any=false;
        try
        {
            foreach(var line in lines)
            {
                if(line is null)return null;
                any=true;
                checked{retail+=line.RetailIrr;total+=line.TotalIrr;discount+=line.DiscountIrr;premium+=line.PremiumIrr;}
            }
            return any?new(retail,total,discount,premium):null;
        }
        catch(OverflowException){return null;}
    }
    public static bool Overlaps(int min,int? max,DateTime? from,DateTime? to,PriceTier other)=>
        min<=(other.MaximumQuantity??int.MaxValue)&&other.MinimumQuantity<=(max??int.MaxValue)
        &&(from??DateTime.MinValue)<=(other.ValidToUtc??DateTime.MaxValue)&&(other.ValidFromUtc??DateTime.MinValue)<=(to??DateTime.MaxValue);
    public static void ValidateTier(int minimumQuantity,int? maximumQuantity,long priceToman)
    {
        if(minimumQuantity<1)throw new ArgumentOutOfRangeException(nameof(minimumQuantity));
        if(maximumQuantity is not null&&maximumQuantity<minimumQuantity)throw new ArgumentException("حداکثر تعداد نمی‌تواند کمتر از حداقل تعداد باشد.");
        _=PositiveIrr(priceToman);
    }
}
