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
    private static bool ValidTierInfo(PriceTierInfo tier)=>tier.Irr>0&&tier.MinimumQuantity>0
        &&(tier.MaximumQuantity is null||tier.MaximumQuantity>=tier.MinimumQuantity);

    // Derived only from the last currently effective configured range. Never
    // persist a synthetic row, expand earlier gaps, or extend inactive dates.
    public static IReadOnlyList<PriceTierInfo> WithDerivedTail(IEnumerable<PriceTierInfo> tiers)
    {
        var current=tiers.Where(ValidTierInfo).OrderBy(x=>x.MinimumQuantity).ThenByDescending(x=>x.Irr).ToList();
        if(current.LastOrDefault() is {MaximumQuantity:int max} last&&max<int.MaxValue)
            current.Add(new PriceTierInfo(max+1,null,last.Irr,true));
        return current;
    }
    public static IReadOnlyList<PriceTierInfo> EffectiveTiers(ProductVariant variant,DateTime nowUtc)=>
        WithDerivedTail(variant.PriceTiers.Where(x=>IsCurrent(x,nowUtc))
            .Select(x=>new PriceTierInfo(x.MinimumQuantity,x.MaximumQuantity,x.PriceIrr)));
    public long SelectPriceIrr(ProductVariant variant,int quantity,DateTime? nowUtc=null)=>SelectPriceIrr(variant.RetailPriceIrr,EffectiveTiers(variant,nowUtc??DateTime.UtcNow),quantity);
    public static long SelectPriceIrr(long retailIrr,IEnumerable<PriceTierInfo> tiers,int quantity)
    {
        if(quantity<1)throw new ArgumentOutOfRangeException(nameof(quantity));
        return WithDerivedTail(tiers).Where(x=>x.MinimumQuantity<=quantity&&(x.MaximumQuantity is null||quantity<=x.MaximumQuantity))
            .OrderByDescending(x=>x.MinimumQuantity).ThenBy(x=>x.Irr).Select(x=>(long?)x.Irr).FirstOrDefault()??retailIrr;
    }
    // Discovery is a read-only presentation decision, not a pricing rule: advertise
    // a lower per-unit price only if a currently effective tier really applies at
    // a larger valid quantity within sellable stock. Quantity gaps, equal/premium
    // tiers and an unbuyable discount do not qualify. Evaluate boundaries through
    // the same authoritative selection (including the virtual last-range tail).
    public static bool HasReachableLowerTierPrice(long retailIrr,IEnumerable<PriceTierInfo> tiers,int minimumOrderQuantity,long availableQuantity)
    {
        if(retailIrr<=0||minimumOrderQuantity<1||availableQuantity<=minimumOrderQuantity||minimumOrderQuantity==int.MaxValue)return false;
        var current=WithDerivedTail(tiers);
        if(current.Count==0)return false;
        var initial=SelectPriceIrr(retailIrr,current,minimumOrderQuantity);
        if(initial<=0||initial>long.MaxValue/minimumOrderQuantity)return false;
        var first=minimumOrderQuantity+1;
        var last=(int)Math.Min(availableQuantity,int.MaxValue);
        var boundaries=current.Select(t=>t.MinimumQuantity)
            .Concat(current.Where(t=>t.MaximumQuantity is int max&&max<int.MaxValue).Select(t=>t.MaximumQuantity!.Value+1))
            .Append(first).Where(q=>q>=first&&q<=last).Distinct();
        foreach(var quantity in boundaries)
        {
            if(!current.Any(t=>t.MinimumQuantity<=quantity&&(t.MaximumQuantity is null||quantity<=t.MaximumQuantity)))continue;
            var unit=SelectPriceIrr(retailIrr,current,quantity);
            if(unit>0&&unit<initial&&unit<=long.MaxValue/quantity)return true;
        }
        return false;
    }
    public static bool HasReachableLowerTierPrice(CatalogVariantInfo variant)=>
        HasReachableLowerTierPrice(variant.RetailIrr,variant.Tiers,variant.MinimumOrderQuantity,variant.AvailableQuantity);
    public static long DefaultUnitIrr(CatalogVariantInfo variant)=>
        SelectPriceIrr(variant.RetailIrr,variant.Tiers,variant.MinimumOrderQuantity);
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
