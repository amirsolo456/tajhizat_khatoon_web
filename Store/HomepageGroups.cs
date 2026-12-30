namespace Store;

public enum HomepageProductGroup
{
    BestSellers = 1,
    Discounted = 2,
    BestValue = 3
}

public sealed record HomepageGroupDefinition(HomepageProductGroup Key, string Slug, string Title, string AdminHint);

public static class HomepageGroups
{
    public const int MaxProducts = 8;
    public static IReadOnlyList<HomepageGroupDefinition> All { get; } =
    [
        new(HomepageProductGroup.BestSellers, "best-sellers", "پرفروش‌ترین‌ها", "محصولاتی را انتخاب کنید که واقعاً سابقه فروش بالایی دارند."),
        new(HomepageProductGroup.Discounted, "discounted", "تخفیف‌خورده‌ها", "فقط محصولاتی را انتخاب کنید که قیمت فعلی آن‌ها واقعاً تخفیف دارد."),
        new(HomepageProductGroup.BestValue, "best-value", "خوش‌قیمت‌ترین‌ها", "محصولات با ارزش خرید مناسب را بر اساس شناخت بازار انتخاب کنید.")
    ];
}

public sealed record HomepageCollection(HomepageGroupDefinition Definition, IReadOnlyList<Product> Products);
