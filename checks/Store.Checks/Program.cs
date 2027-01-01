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
Check(IranAddressDirectory.Provinces.Count==31&&IranAddressDirectory.Provinces.Sum(p=>p.Cities.Count)==1478,"1404 Iran directory has all 31 provinces and 1478 unique province-city choices");
Check(IranAddressDirectory.ContainsCity("زنجان","ابهر")&&IranAddressDirectory.ContainsCity("تهران","تهران")&&
    IranAddressDirectory.ContainsCity("خراسان رضوی","مشهد")&&!IranAddressDirectory.ContainsCity("زنجان","مشهد")&&
    !IranAddressDirectory.ContainsProvince("Other"),"dependent whole-country address directory permits only actual province-city pairs");
Check(new CatalogPage([], 1, 24, 0).TotalPages == 1, "empty page count");
Check(new CatalogPage([], 1, 24, 25).TotalPages == 2, "pagination rounds up");
CategoryNavigationChecks.Run();
SeoChecks.Rules();
if(args.Contains("--seo-sql",StringComparer.Ordinal))await SeoChecks.RunSqlAsync();
DeliverySqlChecks.Rules();
if(args.Contains("--delivery-sql",StringComparer.Ordinal))await DeliverySqlChecks.RunAsync();
var url = new Pagination(1, 2, "/admin/products", "سرنگ", false).Url(2);
Check(url.Contains("p=2") && url.Contains("published=false") && url.Contains("q="), "pagination preserves filters");
Check(PricingService.PositiveIrr(100.1m)==1001,"exact fractional Toman conversion");
Check(PricingService.PositiveIrr(long.MaxValue/10m)==long.MaxValue,"exact IRR maximum");
try { PricingService.PositiveIrr(100.01m); throw new InvalidOperationException("fraction beyond one IRR accepted"); } catch(ArgumentOutOfRangeException) { }
Check(PricingService.SelectPriceIrr(1000,[new PriceTierInfo(2,4,900),new PriceTierInfo(5,9,800),new PriceTierInfo(10,null,700)],10)==700,"tier selection at quantity boundary");
var tailFixture=new[]{new PriceTierInfo(1,1,37_000_000),new PriceTierInfo(2,5,35_000_000)};
foreach(var quantity in new[]{1,2,5,6,7,int.MaxValue})
    Check(PricingService.SelectPriceIrr(18_900_000,tailFixture,quantity)==(quantity==1?37_000_000:35_000_000),"user tier continuation "+quantity);
var extended=tailFixture.Append(new PriceTierInfo(6,10,33_000_000));
Check(PricingService.SelectPriceIrr(18_900_000,extended,11)==33_000_000,"new last tier overrides derived tail");
Check(PricingService.WithDerivedTail(tailFixture).Last()==new PriceTierInfo(6,null,35_000_000,true),"explicit display tail");
Check(PricingService.WithDerivedTail([new PriceTierInfo(int.MaxValue,int.MaxValue,1)]).Count==1,"max int has no overflow or phantom tail");
Check(PricingService.SelectPriceIrr(100,[new PriceTierInfo(2,3,80),new PriceTierInfo(6,7,60)],1)==100
    &&PricingService.SelectPriceIrr(100,[new PriceTierInfo(2,3,80),new PriceTierInfo(6,7,60)],4)==100
    &&PricingService.SelectPriceIrr(100,[new PriceTierInfo(2,3,80),new PriceTierInfo(6,7,60)],8)==60,"retail below first and intermediate gap only");
var clock=new DateTime(2027,1,1,0,0,0,DateTimeKind.Utc);
var dated=new Store.Data.ProductVariant{RetailPriceIrr=100,PriceTiers={
    new Store.Data.PriceTier{MinimumQuantity=1,MaximumQuantity=2,PriceIrr=90},
    new Store.Data.PriceTier{MinimumQuantity=3,MaximumQuantity=4,PriceIrr=70,ValidToUtc=clock.AddSeconds(-1)},
    new Store.Data.PriceTier{MinimumQuantity=5,MaximumQuantity=6,PriceIrr=60,ValidFromUtc=clock.AddSeconds(1)},
    new Store.Data.PriceTier{MinimumQuantity=7,MaximumQuantity=8,PriceIrr=50,IsActive=false}}};
Check(new PricingService().SelectPriceIrr(dated,10,clock)==90&&PricingService.EffectiveTiers(dated,clock).Last().MinimumQuantity==3,"expired future inactive ranges cannot become effective tail");
Check(PricingService.HasReachableLowerTierPrice(18_900_000,tailFixture,1,7),"tier discovery recognizes actual lower unit and virtual continuation");
Check(!PricingService.HasReachableLowerTierPrice(18_900_000,tailFixture,1,1)
    &&!PricingService.HasReachableLowerTierPrice(18_900_000,tailFixture,2,7),"tier discovery hides unavailable and already lowest-minimum price");
Check(!PricingService.HasReachableLowerTierPrice(100,[],1,20)
    &&!PricingService.HasReachableLowerTierPrice(100,[new PriceTierInfo(2,null,100)],1,20)
    &&!PricingService.HasReachableLowerTierPrice(100,[new PriceTierInfo(2,null,110)],1,20),"no tiers, equal tiers and premiums do not advertise savings");
Check(!PricingService.HasReachableLowerTierPrice(100,[new PriceTierInfo(1,1,200),new PriceTierInfo(5,null,200)],1,20),"uncovered retail quantity gap is not an advertised tier");
Check(!PricingService.HasReachableLowerTierPrice(dated.RetailPriceIrr,PricingService.EffectiveTiers(dated,clock),1,20),"expired, future and disabled tiers never qualify for discovery");
Check(!PricingService.HasReachableLowerTierPrice(long.MaxValue,[new PriceTierInfo(2,null,long.MaxValue-1)],1,2)
    &&!PricingService.HasReachableLowerTierPrice(100,[new PriceTierInfo(int.MaxValue,null,1)],int.MaxValue,long.MaxValue),"tier discovery rejects unquotable and integer-boundary quantities");
Check(PricingService.HasReachableLowerTierPrice(100,[new PriceTierInfo(1,1,100),new PriceTierInfo(int.MaxValue,int.MaxValue,1)],1,int.MaxValue),"reachable maximum integer discount without overflow");

Check(PricingService.CartLineAmounts(1001,901,3)==new CartAmounts(3003,2703,300,0),"cart exact IRR line and genuine discount");
Check(PricingService.CartLineAmounts(1000,1200,2)==new CartAmounts(2000,2400,0,400),"tier premium is not a fake discount");
Check(PricingService.CartLineAmounts(long.MaxValue,long.MaxValue,2) is null,"cart line overflow has no price");
Check(PricingService.CartLineAmounts(1000,null,1) is null,"unpriced line is invalid");
Check(PricingService.CartTotal([new CartAmounts(3003,2703,300,0),new CartAmounts(2000,2400,0,400)])==new CartAmounts(5003,5103,300,400),"exact multi-line totals including premium");
Check(PricingService.CartTotal([new CartAmounts(100,100,0,0),null]) is null,"no misleading partial aggregate");
Check(PricingService.CartTotal([new CartAmounts(long.MaxValue,long.MaxValue,0,0),new CartAmounts(1,1,0,0)]) is null,"cart subtotal overflow fails closed");
var tier=new Store.Data.PriceTier{MinimumQuantity=5,MaximumQuantity=9,ValidFromUtc=new DateTime(2026,1,1),ValidToUtc=new DateTime(2026,1,31)};
Check(PricingService.Overlaps(9,10,new DateTime(2026,1,31),null,tier),"inclusive date and quantity overlap");
Check(!PricingService.Overlaps(9,10,new DateTime(2026,2,1),null,tier),"disjoint time window");
if(args.Contains("--inventory-sql",StringComparer.Ordinal))await InventorySqlChecks.RunAsync();
if(args.Contains("--security-sql",StringComparer.Ordinal))await SecuritySqlChecks.CreateNonAdministratorAsync();
foreach(var mode in new[]{"prepare-display","display-consent","display-withdrawn"})
    if(args.Contains("--customer-"+mode+"-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync(mode);
Check(CustomerDisplayNameRules.Normalize("  امیر   خاتون ")=="امیر خاتون","normalize Persian display name");
Check(CustomerDisplayNameRules.Normalize("محمد\u200cعلی")=="محمد\u200cعلی","allow Persian zero-width non-joiner in names");
Check(CustomerDisplayNameRules.Normalize("09120000003") is null&&CustomerDisplayNameRules.Normalize("۰۹۱۲۰۰۰۰۰۰۳") is null&&CustomerDisplayNameRules.Normalize("٠٩١٢٠٠٠٠٠٠٣") is null,"all normal phone digits refused");
Check(CustomerDisplayNameRules.Normalize("Amir\u202e") is null&&CustomerDisplayNameRules.Normalize("<script>") is null&&CustomerDisplayNameRules.Normalize("a@b.com") is null,"reject bidi controls and markup or identifiers");
Check(CustomerDisplayNameRules.PublicAttribution("Amir",null)==CustomerDisplayNameRules.Anonymous&&CustomerDisplayNameRules.PublicAttribution("09120000003",DateTime.UtcNow)==CustomerDisplayNameRules.Anonymous,"public attribution requires valid label and explicit consent");
Check(CustomerDisplayNameRules.PublicAttribution("Amir",DateTime.UtcNow)=="Amir","explicit consent only uses display label");
if(args.Contains("--customer-expire-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync("expire");
if(args.Contains("--customer-resend-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync("resend");
if(args.Contains("--customer-check-sql",StringComparer.Ordinal))await CustomerAuthSqlChecks.RunAsync("check");
Check(CustomerPhone.Normalize("۰۹۱۲۰۰۰۰۰۰۳")=="+989120000003","normalize Persian customer phone");
Check(CustomerPhone.Normalize("00989120000003")=="+989120000003","normalize international customer phone");
Check(CustomerPhone.Normalize("+12025550123") is null,"reject unsupported phone");
await KavenegarSenderChecks.RunAsync();

foreach(var mode in new[]{"prepare","snapshot","resend","expire","disable","enable","price-850","price-875","price-premium","price-expired","price-restore","minimum-2","minimum-3","minimum-restore","minimum-injector-6","minimum-injector-restore","tail-cart-on","tail-cart-off","address-legacy","check"})
    if(args.Contains("--cart-"+mode+"-sql",StringComparer.Ordinal))await CartSqlChecks.RunAsync(mode);

foreach(var mode in new[]{"prepare","state","expire","pay","history","customer-history","identity-change","identity-restore","inconsistent-hold","late-payment","invariants"})
    if(args.Contains("--order-"+mode+"-sql",StringComparer.Ordinal))await OrderSqlChecks.RunAsync(mode);
