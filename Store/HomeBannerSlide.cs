namespace Store;

// Decorative storefront slides share one source list. Each artwork spans the complete
// showcase, while title, description and link remain native, server-rendered content.
public sealed record HomeBannerSlide(string ImageUrl,int Width,int Height,string Title,string Description,string Link,string Action);
