using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

/// <summary>Only public, current, canonical catalog and attested information pages.
/// No request host, session, query string, prices, or private data is used.</summary>
public sealed class StorefrontSitemap(KhatoonDbContext db, StorefrontPublishing publishing, PublicInformationService information)
{
    public const int MaximumUrls = 50_000;
    public const int MaximumBytes = 50 * 1024 * 1024;

    public async Task<string?> ReadAsync(CancellationToken ct)
    {
        if (!publishing.IndexingEnabled) return null;
        var eligible = EfCatalog.Published(db);
        var products = await eligible.OrderBy(p => p.Slug).Select(p => p.Slug)
            .Take(MaximumUrls + 1).ToListAsync(ct);
        if(products.Count > MaximumUrls) return null;
        var categories = await db.Categories.AsNoTracking()
            .Where(c => c.IsActive && !c.IsArchived && eligible.Any(p => p.ProductCategories.Any(pc => pc.CategoryId == c.Id)))
            .OrderBy(c => c.Slug).Select(c => c.Slug).Take(MaximumUrls + 1).ToListAsync(ct);
        if(categories.Count > MaximumUrls) return null;
        var pages = await information.PublishedAsync(ct);
        return Render(publishing, products, categories, pages.Select(p => p.Slug));
    }

    /// <summary>Build XML from exclusively public slug projections; fail closed
    /// if the URL/byte limits require a split sitemap in a later release.</summary>
    public static string? Render(StorefrontPublishing publishing, IEnumerable<string> products,
        IEnumerable<string> categories, IEnumerable<string> informationSlugs)
    {
        if(!publishing.IndexingEnabled) return null;
        var paths = new HashSet<string>(StringComparer.Ordinal) { "/" };
        foreach(var slug in products)
        {
            if(!CatalogRules.IsValidSlug(slug) || PaymentPilot.IsTestSlug(slug)) continue;
            paths.Add("/products");
            paths.Add("/product/" + slug);
            if(paths.Count > MaximumUrls) return null;
        }
        // Category query is already scoped to at least one public product;
        // an empty store exposes no listing or category discovery URLs.
        if(paths.Contains("/products"))
            foreach(var slug in categories)
            {
                if(!CatalogRules.IsValidSlug(slug)) continue;
                paths.Add("/category/" + slug);
                if(paths.Count > MaximumUrls) return null;
            }
        foreach(var slug in informationSlugs)
        {
            if(PublicInformationCatalog.Find(slug) is null) continue;
            paths.Add("/information/" + slug);
            if(paths.Count > MaximumUrls) return null;
        }
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var root = new XElement(ns + "urlset");
        foreach(var path in paths.Order(StringComparer.Ordinal))
        {
            var url = publishing.CanonicalUrl(path);
            if(url is null || url.Length >= 2048) return null;
            root.Add(new XElement(ns + "url", new XElement(ns + "loc", url)));
        }
        // No lastmod, changefreq, or priority: price, stock, and media changes
        // do not share a reliably authoritative public last-modified timestamp.
        var xml = root.ToString(SaveOptions.DisableFormatting);
        return Encoding.UTF8.GetByteCount(xml) <= MaximumBytes ? xml : null;
    }
}
