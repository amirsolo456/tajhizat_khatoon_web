namespace Store;

public record Category(string Slug, string Name);
public record ProductSpecificationInfo(string Name,string Value,string? Unit);
public record Product(Category Category, string Slug, string Name, string Sku, long Irr,
    string Description, long AvailableQuantity = 0, int VariantCount = 1, IReadOnlyList<ProductSpecificationInfo>? Specifications = null);

public record CatalogPage(IReadOnlyList<Product> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalCount / PageSize));
}

public interface ICatalog
{
    Task<Product?> FindAsync(string slug, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<CatalogPage> SearchPageAsync(string? query = null, string? categorySlug = null,
        int page = 1, int pageSize = 24, CancellationToken cancellationToken = default);
}
