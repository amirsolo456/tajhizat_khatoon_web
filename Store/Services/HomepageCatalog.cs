using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class HomepageCatalog(KhatoonDbContext db)
{
    // One bounded, read-only query for all groups. Reuse the already loaded catalog DTOs.
    public async Task<IReadOnlyList<HomepageCollection>> GetCollectionsAsync(
        IReadOnlyList<Store.Product> catalog, CancellationToken cancellationToken = default)
    {
        var productsBySlug = catalog.ToDictionary(p => p.Slug, StringComparer.Ordinal);
        var placements = await db.HomepageProductPlacements.AsNoTracking()
            .Where(x => x.Product.IsPublished && x.Product.IsActive && !x.Product.IsArchived)
            .OrderBy(x => x.Group).ThenBy(x => x.SortOrder)
            .Select(x => new { x.Group, x.Product.Slug })
            .ToListAsync(cancellationToken);

        return HomepageGroups.All.Select(definition => new HomepageCollection(
            definition, placements.Where(x => x.Group == definition.Key && productsBySlug.ContainsKey(x.Slug))
                .Select(x => productsBySlug[x.Slug]).Take(HomepageGroups.MaxProducts).ToList()
        )).ToList();
    }
}
