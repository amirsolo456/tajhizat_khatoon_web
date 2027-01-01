using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Store;
using Store.Data;
using Store.Services;

internal static class SeoChecks
{
    private static void Check(bool ok,string detail)
    {
        if(!ok) throw new InvalidOperationException(detail);
        Console.WriteLine("PASS: "+detail);
    }
    private sealed class TestHost:IWebHostEnvironment
    {
        public string EnvironmentName {get;set;}=Environments.Production;
        public string ApplicationName {get;set;}="OfflineSeoChecks";
        public string WebRootPath {get;set;}="";
        public IFileProvider WebRootFileProvider {get;set;}=new NullFileProvider();
        public string ContentRootPath {get;set;}="";
        public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
    }
    private const string Origin="https://example.invalid";
    private static StorefrontPublishing Policy(bool enabled, string? environment=null,string? origin=Origin)
    {
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Storefront:IndexingEnabled"]=enabled.ToString(),
            ["Storefront:CanonicalOrigin"]=origin
        }).Build();
        return new(configuration,new TestHost{EnvironmentName=environment??Environments.Production});
    }
    private static string[] Locations(string xml)
    {
        XNamespace ns="http://www.sitemaps.org/schemas/sitemap/0.9";
        var root=XElement.Parse(xml);
        Check(root.Name==ns+"urlset" && root.Elements().All(x=>x.Name==ns+"url"&&x.Elements().Count()==1&&x.Element(ns+"loc") is not null),"valid canonical-only sitemap XML");
        return root.Elements().Select(x=>x.Element(ns+"loc")!.Value).ToArray();
    }
    public static void Rules()
    {
        foreach(var disabled in new[]{Policy(false),Policy(true,Environments.Development),Policy(true,origin:"http://example.invalid"),Policy(true,origin:Origin+"/wrong-path"),Policy(true,origin:null)})
        {
            Check(!disabled.IndexingEnabled && disabled.RobotsText()=="User-agent: *\nDisallow: /\n" &&
                StorefrontSitemap.Render(disabled,["waterer"],["stock"],["about"]) is null,"sitemap and robots fail closed until explicit production launch");
        }
        var enabled=Policy(true);
        Check(enabled.RobotsText().Contains("Sitemap: "+Origin+"/sitemap.xml\n")&&enabled.RobotsText().Contains("Disallow: /cart\n")&&enabled.RobotsText().Contains("Disallow: /payments\n"),"canonical sitemap location and private exclusions in enabled robots");
        var product="آبخوری-شناوردار";
        var category="آبخوری";
        var xml=StorefrontSitemap.Render(enabled,[product,product,"khatoon-payment-test-secret","KHATOON-PAYMENT-TEST-hidden","../admin","wrong?arg=private"],[category,category,"../admin"],["about","about","internal","../admin"])!;
        var loc=Locations(xml);
        Check(loc.SequenceEqual(new[]{"/","/category/"+category,"/information/about","/product/"+product,"/products"}
                .Select(p=>enabled.CanonicalUrl(p)!)),"only unique canonical public paths, valid encoded Persian slug, no test product or untrusted path");
        Check(loc.All(u=>new Uri(u).Host=="example.invalid"&&new Uri(u).Query=="") &&
            Uri.UnescapeDataString(loc.Single(u=>u.Contains("/product/"))).EndsWith("/product/"+product,StringComparison.Ordinal),"fixed host and roundtrip Persian canonical path");
        Check(Locations(StorefrontSitemap.Render(enabled,[],[category],["privacy"])!).SequenceEqual(new[]{Origin+"/",Origin+"/information/privacy"}),"empty store omits empty product/categories but retains published information");
        Check(StorefrontSitemap.Render(enabled,Enumerable.Range(0,StorefrontSitemap.MaximumUrls).Select(i=>"product-"+i),[],[]) is null,"oversized sitemap fails closed; does not truncate");
    }

    public static async Task RunSqlAsync()
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        await using var db=new KhatoonDbContext(new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options);
        var ct=CancellationToken.None;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Existing public-information integration creates and then withdraws
            // all seven disposable pages. Temporarily publish one and force a
            // different one draft to prove the SQL projection, then roll back.
            var about=await db.PublicInformationPages.SingleAsync(x=>x.Kind==PublicInformationKind.About,ct);
            var contact=await db.PublicInformationPages.SingleAsync(x=>x.Kind==PublicInformationKind.Contact,ct);
            about.IsPublished=true;about.PublishedUtc=DateTime.UtcNow;
            contact.IsPublished=false;contact.PublishedUtc=null;
            await db.SaveChangesAsync(ct);
            var policy=Policy(true);
            var service=new StorefrontSitemap(db,policy,new PublicInformationService(db));
            var actual=Locations((await service.ReadAsync(ct))!);
            Check(actual.Contains(Origin+"/information/about")&&!actual.Contains(Origin+"/information/contact"),"live SQL sitemap contains published and excludes draft information");
            var published=await db.Products.AsNoTracking().Where(p=>p.IsPublished&&p.IsActive&&!p.IsArchived&&
                p.ProductCategories.Any(x=>x.Category.IsActive&&!x.Category.IsArchived)&&
                p.Variants.Any(v=>v.IsActive&&!v.IsArchived&&v.RetailPriceIrr>0)&&!p.Slug.StartsWith("khatoon-payment-test-"))
                .Select(p=>new{p.Slug,Categories=p.ProductCategories.Where(x=>x.Category.IsActive&&!x.Category.IsArchived).Select(x=>x.Category.Slug).ToList()}).ToListAsync(ct);
            var expectedProducts=published.Select(p=>policy.CanonicalUrl("/product/"+p.Slug)!).ToHashSet(StringComparer.Ordinal);
            var expectedCategories=published.SelectMany(p=>p.Categories).Select(s=>policy.CanonicalUrl("/category/"+s)!).ToHashSet(StringComparer.Ordinal);
            Check(expectedProducts.Count>0 && expectedProducts.SetEquals(actual.Where(x=>x.Contains("/product/",StringComparison.Ordinal))),"sitemap SQL matches current publicly eligible products");
            Check(expectedCategories.SetEquals(actual.Where(x=>x.Contains("/category/",StringComparison.Ordinal))),"sitemap SQL matches only active categories of publicly eligible products");
            Check(await new StorefrontSitemap(db,Policy(false),new PublicInformationService(db)).ReadAsync(ct) is null,"disabled sitemap refuses DB export");
        }
        finally { await tx.RollbackAsync(ct); }
    }
}
