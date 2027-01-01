namespace Store;

/// <summary>Indexing is a deliberate release operation, never inferred from request host headers.</summary>
public sealed class StorefrontPublishing(IConfiguration configuration, IWebHostEnvironment environment)
{
    public Uri? CanonicalOrigin
    {
        get
        {
            var value = configuration["Storefront:CanonicalOrigin"];
            return Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrWhiteSpace(uri.Host)
                && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query)
                && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.UserInfo)
                ? uri : null;
        }
    }

    public bool IndexingEnabled =>
        environment.IsProduction() && configuration.GetValue<bool>("Storefront:IndexingEnabled")
        && CanonicalOrigin is not null;

    public string RobotsText()
    {
        if(!IndexingEnabled) return "User-agent: *\nDisallow: /\n";
        return "User-agent: *\nDisallow: /admin\nDisallow: /account\nDisallow: /customer\nDisallow: /cart\nDisallow: /payments\nDisallow: /api/\nDisallow: /components\nDisallow: /health/\n"
            + "Sitemap: " + CanonicalUrl("/sitemap.xml") + "\n";
    }

    public string? CanonicalUrl(string path, int page = 1)
    {
        if (CanonicalOrigin is not { } origin || !path.StartsWith('/') || path.StartsWith("//")) return null;
        var builder = new UriBuilder(origin) { Path = path, Query = page > 1 ? $"p={page}" : "" };
        return builder.Uri.AbsoluteUri;
    }
}
