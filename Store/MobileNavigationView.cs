namespace Store;
public sealed record MobileNavigationView(IReadOnlyList<Category> Categories,bool Customer,long Count);
public static class StoreTrustSeal
{
    public const string Code = "0Brj2IAfGSb9v9C5ZD8C3LCqBKlmelzz";
    public const string Link = "https://trustseal.enamad.ir/?id=9613583&Code=" + Code;
    public const string Image = "https://trustseal.enamad.ir/logo.aspx?id=9613583&Code=" + Code;
}
