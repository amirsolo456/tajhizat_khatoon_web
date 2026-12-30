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
