using Store;
using Store.Services;

// Dependency-free regression executable: throws/non-zero exit on any failure.
static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine("PASS: " + description);
}
static bool RejectsAmount(long amount)
{
    try { CatalogRules.TomanToIrr(amount); return false; }
    catch (ArgumentOutOfRangeException) { return true; }
}
Check(CatalogRules.TomanToIrr(3_500_000) == 35_000_000, "Toman converts to integer IRR");
Check(CatalogRules.TomanToIrr(CatalogRules.MaxToman) == 9_223_372_036_854_775_800L, "safe maximum");
Check(RejectsAmount(CatalogRules.MaxToman + 1), "overflow rejected");
Check(RejectsAmount(-1), "negative money rejected");
Check(CatalogRules.SearchText("  كالا ي ۵٠  ") == "کالا ی 50", "Persian/Arabic search normalization");
Check(CatalogRules.PersianDigits("50") == "۵۰", "Persian search digit alternative");
Check(CatalogRules.ArabicDigits("50") == "٥٠", "Arabic search digit alternative");
Check(CatalogRules.IsValidSlug(CatalogRules.Slug("  لامپ-۲۵۰ ")), "Persian slug allowed");
Check(!CatalogRules.IsValidSlug("../admin"), "invalid slug rejected");
Check(!CatalogRules.IsValidSlug("سـرنگ/5"), "path separator rejected");
Check(CatalogRules.IsValidSku(CatalogRules.Sku(" kh-۱۰۱ ")), "normalized SKU accepted");
Check(CatalogRules.Sku(" kh-۱۰۱ ") == "KH-101", "SKU is canonical");
Check(!CatalogRules.IsValidSku("abc/def"), "invalid SKU rejected");
Check(CatalogRules.PageSize(10000) == 100 && CatalogRules.PageSize(0) == 1, "bounded page size");
Check(new CatalogPage([], 1, 24, 0).TotalPages == 1, "empty page count");
Check(new CatalogPage([], 1, 24, 25).TotalPages == 2, "pagination rounds up");
var url = new Pagination(1, 2, "/admin/products", "سرنگ", false).Url(2);
Check(url.Contains("p=2") && url.Contains("published=false") && url.Contains("q="), "pagination preserves filters");
Check(PricingService.PositiveIrr(100.1m)==1001,"exact fractional Toman conversion");
Check(PricingService.PositiveIrr(long.MaxValue/10m)==long.MaxValue,"exact IRR maximum");
try { PricingService.PositiveIrr(100.01m); throw new InvalidOperationException("fraction beyond one IRR accepted"); } catch(ArgumentOutOfRangeException) { }
Check(PricingService.SelectPriceIrr(1000,[new PriceTierInfo(2,4,900),new PriceTierInfo(5,9,800),new PriceTierInfo(10,null,700)],10)==700,"tier selection at quantity boundary");
var tier=new Store.Data.PriceTier{MinimumQuantity=5,MaximumQuantity=9,ValidFromUtc=new DateTime(2026,1,1),ValidToUtc=new DateTime(2026,1,31)};
Check(PricingService.Overlaps(9,10,new DateTime(2026,1,31),null,tier),"inclusive date and quantity overlap");
Check(!PricingService.Overlaps(9,10,new DateTime(2026,2,1),null,tier),"disjoint time window");
if(args.Contains("--inventory-sql",StringComparer.Ordinal))await InventorySqlChecks.RunAsync();
if(args.Contains("--security-sql",StringComparer.Ordinal))await SecuritySqlChecks.CreateNonAdministratorAsync();
if(args.Contains("--customer-expire-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync("expire");
if(args.Contains("--customer-resend-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync("resend");
if(args.Contains("--customer-check-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync("check");
Check(CustomerPhone.Normalize("۰۹۱۲۰۰۰۰۰۰۳")=="+989120000003","normalize Persian customer phone");
Check(CustomerPhone.Normalize("00989120000003")=="+989120000003","normalize international customer phone");
Check(CustomerPhone.Normalize("+12025550123") is null,"reject unsupported phone");

foreach(var mode in new[]{"prepare","snapshot","resend","expire","disable","enable","check"})
    if(args.Contains("--cart-"+mode+"-sql",StringComparer.Ordinal))await CartSqlChecks.RunAsync(mode);
