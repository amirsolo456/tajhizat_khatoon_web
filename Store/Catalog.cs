namespace Store;

public record Category(string Slug, string Name,string? ImageUrl=null)
{
    // Navigation metadata is only used server-side; keep existing public product JSON intact.
    [System.Text.Json.Serialization.JsonIgnore] public long? Id { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public long? ParentId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public int SortOrder { get; init; }
}
public record CatalogBrand(string Name,string? LogoUrl=null);
public record CatalogImage(string Url,string ThumbnailUrl,string AlternativeText,int DisplayOrder=0);
public record CatalogVideo(string Url,string PosterUrl,string Title,int DisplayOrder,int DurationSeconds);
public record ProductMedia(Product Product,bool Detail=false,bool Featured=false);
public record ProductSpecificationInfo(string Name,string Value,string? Unit);
public record PriceTierInfo(int MinimumQuantity,int? MaximumQuantity,long Irr,bool IsDerived=false);
public record CatalogVariantInfo(long Id,string Sku,string? Model,string? Color,string? Capacity,string? Power,string? Size,long RetailIrr,long AvailableQuantity,IReadOnlyList<string> Attributes,IReadOnlyList<PriceTierInfo> Tiers,int MinimumOrderQuantity=1);
public record PriceQuote(long VariantId,string Sku,int Quantity,long UnitIrr,long TotalIrr,long AvailableQuantity,int MinimumOrderQuantity=1);
public record Product(Category Category, string Slug, string Name, string Sku, long Irr,
    string Description, long AvailableQuantity = 0, int VariantCount = 1, IReadOnlyList<ProductSpecificationInfo>? Specifications = null, IReadOnlyList<CatalogVariantInfo>? Variants = null,IReadOnlyList<CatalogImage>? Images=null,CatalogBrand? Brand=null,CatalogImage? CardImage=null,IReadOnlyList<CatalogImage>? GalleryImages=null,IReadOnlyList<CatalogVideo>? Videos=null,string? SeoTitle=null,string? SeoDescription=null,int MinimumOrderQuantity=1)
{
    // Only the homepage discovery card uses this qualifying variant. Public
    // catalog JSON and ordinary product cards keep their existing contract.
    [System.Text.Json.Serialization.JsonIgnore] public long? TierDiscoveryVariantId { get; init; }
}

public record CatalogPage(IReadOnlyList<Product> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalCount / PageSize));
}

public interface ICatalog
{
    Task<Product?> FindAsync(string slug, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CatalogBrand>> GetBrandsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Product>> GetTieredProductsAsync(CancellationToken cancellationToken = default);
    Task<CatalogPage> SearchPageAsync(string? query = null, string? categorySlug = null,
        int page = 1, int pageSize = 24, CancellationToken cancellationToken = default);
}
