using Store.Data;

namespace Store.Services;

public sealed class PricingService
{
    public long ToIrr(long toman) => CatalogRules.TomanToIrr(toman);

    public long SelectPriceIrr(ProductVariant variant, int quantity, DateTime? nowUtc = null)
    {
        if (quantity < 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        var now = nowUtc ?? DateTime.UtcNow;
        var tier = variant.PriceTiers
            .Where(x => x.IsActive && !x.IsArchived && x.MinimumQuantity <= quantity &&
                        (x.MaximumQuantity is null || quantity <= x.MaximumQuantity) &&
                        (x.ValidFromUtc is null || x.ValidFromUtc <= now) &&
                        (x.ValidToUtc is null || x.ValidToUtc >= now))
            .OrderByDescending(x => x.MinimumQuantity)
            .ThenBy(x => x.PriceIrr)
            .FirstOrDefault();
        return tier?.PriceIrr ?? variant.RetailPriceIrr;
    }

    public static void ValidateTier(int minimumQuantity, int? maximumQuantity, long priceToman)
    {
        if (minimumQuantity < 1) throw new ArgumentOutOfRangeException(nameof(minimumQuantity), "حداقل تعداد باید حداقل یک باشد.");
        if (maximumQuantity is not null && maximumQuantity < minimumQuantity) throw new ArgumentException("حداکثر تعداد نمی‌تواند کمتر از حداقل تعداد باشد.");
        _ = CatalogRules.TomanToIrr(priceToman);
    }
}
