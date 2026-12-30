using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class EfCatalog(KhatoonDbContext db) : ICatalog
{
    private static Product Map(Data.Product p) => new(
        p.ProductCategories.OrderBy(x => x.Category.SortOrder).Select(x => new Category(x.Category.Slug, x.Category.DisplayName)).FirstOrDefault() ?? new Category("", ""),
        p.Slug, p.PersianName, p.Variants.OrderBy(x => x.Id).Select(x => x.Sku).FirstOrDefault() ?? "", p.Variants.OrderBy(x => x.Id).Select(x => x.RetailPriceIrr).FirstOrDefault(), p.FullDescription ?? p.ShortDescription ?? "");
    private IQueryable<Data.Product> Published() => db.Products.AsNoTracking().Where(p => p.IsPublished && p.IsActive && !p.IsArchived).Include(p => p.ProductCategories).ThenInclude(x => x.Category).Include(p => p.Variants);
    public async Task<IReadOnlyList<Product>> GetItemsAsync(CancellationToken cancellationToken = default) => (await Published().OrderBy(p => p.PersianName).ToListAsync(cancellationToken)).Select(Map).ToList();
    public async Task<Product?> FindAsync(string slug, CancellationToken cancellationToken = default) => (await Published().SingleOrDefaultAsync(p => p.Slug == slug, cancellationToken)) is { } p ? Map(p) : null;
    public async Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default) => await db.Categories.AsNoTracking().Where(x => x.IsActive && !x.IsArchived).OrderBy(x => x.SortOrder).Select(x => new Category(x.Slug, x.DisplayName)).ToListAsync(cancellationToken);
    public async Task<IReadOnlyList<Product>> SearchAsync(string? query, string? categorySlug = null, CancellationToken cancellationToken = default) { var q = Published(); if (!string.IsNullOrWhiteSpace(categorySlug)) q = q.Where(p => p.ProductCategories.Any(x => x.Category.Slug == categorySlug)); if (!string.IsNullOrWhiteSpace(query)) q = q.Where(p => p.PersianName.Contains(query) || (p.EnglishName != null && p.EnglishName.Contains(query)) || p.Variants.Any(v => v.Sku.Contains(query))); return (await q.OrderBy(p => p.PersianName).ToListAsync(cancellationToken)).Select(Map).ToList(); }
}