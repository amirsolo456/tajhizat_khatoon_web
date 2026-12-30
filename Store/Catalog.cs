namespace Store;

public record Category(string Slug, string Name);
public record Product(Category Category, string Slug, string Name, string Sku, long Irr, string Description);

public interface ICatalog
{
    Task<IReadOnlyList<Product>> GetItemsAsync(CancellationToken cancellationToken = default);
    Task<Product?> FindAsync(string slug, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Product>> SearchAsync(string? query, string? categorySlug = null, CancellationToken cancellationToken = default);
}