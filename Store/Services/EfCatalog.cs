using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class EfCatalog(KhatoonDbContext db) : ICatalog
{
    private IReadOnlyList<Category>? categories;

    // Only active categories and variants are eligible for public display.
    private IQueryable<Data.Product> Published() =>
        db.Products.AsNoTracking().Where(p => p.IsPublished && p.IsActive && !p.IsArchived
            && p.ProductCategories.Any(x => x.Category.IsActive && !x.Category.IsArchived)
            && p.Variants.Any(v => v.IsActive && !v.IsArchived && v.RetailPriceIrr > 0));

    private static IQueryable<Data.Product> WithDisplayData(IQueryable<Data.Product> query) =>
        query.Include(p => p.ProductCategories.Where(c => c.Category.IsActive && !c.Category.IsArchived))
                .ThenInclude(c => c.Category)
            .Include(p => p.Variants.Where(v => v.IsActive && !v.IsArchived && v.RetailPriceIrr > 0))
                .ThenInclude(v => v.InventoryBalances.Where(i => i.IsActive && !i.IsArchived
                    && i.Warehouse.IsActive && !i.Warehouse.IsArchived))
            .AsSplitQuery();

    private static Product? Map(Data.Product p, string? categorySlug = null, bool includeSpecifications = false)
    {
        var links = p.ProductCategories.OrderBy(c => c.Category.SortOrder).ThenBy(c => c.CategoryId);
        var category = links.FirstOrDefault(c => c.Category.Slug == categorySlug) ?? links.FirstOrDefault();
        // The displayed price is the lowest active retail variant, never an archived SKU.
        // List reads remain lightweight; detail reads also carry available variant and effective tier data.
        var variants = p.Variants.OrderBy(v => v.RetailPriceIrr).ThenBy(v => v.Id).ToList();
        var variant = variants.FirstOrDefault();
        if (category is null || variant is null) return null;
        var stock = variant.InventoryBalances.Sum(i => i.OnHandQuantity - i.ReservedQuantity);
        return new Product(new Category(category.Category.Slug, category.Category.DisplayName),
            p.Slug, p.PersianName, variant.Sku, variant.RetailPriceIrr,
            p.FullDescription ?? p.ShortDescription ?? "", stock, variants.Count,
            includeSpecifications ? p.Specifications.OrderBy(s => s.Id).Select(s => new ProductSpecificationInfo(s.Name,s.Value,s.Unit)).ToList() : null,
            includeSpecifications ? variants.Select(v => new CatalogVariantInfo(v.Id,v.Sku,v.Model,v.Color,v.Capacity,v.Power,v.Size,v.RetailPriceIrr,
                v.InventoryBalances.Sum(i=>i.OnHandQuantity-i.ReservedQuantity),v.AttributeValues.Where(a=>a.AttributeValue.IsActive&&!a.AttributeValue.IsArchived&&a.AttributeValue.Definition.IsActive&&!a.AttributeValue.Definition.IsArchived).OrderBy(a=>a.AttributeValue.Definition.Name).ThenBy(a=>a.AttributeValue.Value).Select(a=>a.AttributeValue.Definition.Name+": "+a.AttributeValue.Value).ToList(),
                PricingService.EffectiveTiers(v,DateTime.UtcNow))).ToList() : null);
    }

    public async Task<Product?> FindAsync(string slug, CancellationToken cancellationToken = default)
    {
        var item = await WithDisplayData(Published().Where(p => p.Slug == slug))
            .Include(p => p.Specifications.Where(s => s.IsActive && !s.IsArchived))
            .Include(p => p.Variants.Where(v => v.IsActive && !v.IsArchived && v.RetailPriceIrr > 0))
                .ThenInclude(v => v.PriceTiers.Where(t=>t.IsActive&&!t.IsArchived))
            .Include(p => p.Variants.Where(v => v.IsActive && !v.IsArchived && v.RetailPriceIrr > 0))
                .ThenInclude(v=>v.AttributeValues).ThenInclude(a=>a.AttributeValue).ThenInclude(a=>a.Definition)
            .SingleOrDefaultAsync(cancellationToken);
        return item is null ? null : Map(item, includeSpecifications: true);
    }

    public async Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default)
    {
        return categories ??= await db.Categories.AsNoTracking()
            .Where(x => x.IsActive && !x.IsArchived)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new Category(x.Slug, x.DisplayName)).ToListAsync(cancellationToken);
    }

    public async Task<CatalogPage> SearchPageAsync(string? query = null, string? categorySlug = null,
        int page = 1, int pageSize = 24, CancellationToken cancellationToken = default)
    {
        var q = Published();
        pageSize = CatalogRules.PageSize(pageSize);
        if (!string.IsNullOrWhiteSpace(categorySlug))
            q = q.Where(p => p.ProductCategories.Any(x => x.Category.Slug == categorySlug
                && x.Category.IsActive && !x.Category.IsArchived));

        var term = CatalogRules.SearchText(query);
        if (term.Length > 0)
        {
            var persianTerm = CatalogRules.PersianDigits(term);
            var arabicTerm = CatalogRules.ArabicDigits(term);
            q = q.Where(p =>
                p.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(term)
                || p.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(persianTerm)
                || p.PersianName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(arabicTerm)
                || (p.EnglishName != null && p.EnglishName.Contains(term))
                || p.ProductCategories.Any(c => c.Category.IsActive && !c.Category.IsArchived
                    && c.Category.DisplayName.Replace("ي", "ی").Replace("ى", "ی").Replace("ك", "ک").Contains(term))
                || p.Variants.Any(v => v.IsActive && !v.IsArchived && v.Sku.Contains(term)));
        }

        var count = await q.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling((double)count / pageSize));
        page = Math.Clamp(CatalogRules.Page(page), 1, totalPages);
        var items = await WithDisplayData(q.OrderBy(p => p.PersianName).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        return new CatalogPage(items.Select(p => Map(p, categorySlug)).OfType<Product>().ToList(), page, pageSize, count);
    }
}
