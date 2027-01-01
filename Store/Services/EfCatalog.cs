using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed class EfCatalog(KhatoonDbContext db,PaymentRuntime? runtime=null,IHttpContextAccessor? contextAccessor=null,CartSession? session=null) : ICatalog
{
    private IReadOnlyList<Category>? categories;

    // Only active categories and variants are eligible for public display.
    internal static IQueryable<Data.Product> Published(KhatoonDbContext db) => PublishedIncludingPilot(db).Where(p=>!p.Slug.StartsWith(PaymentPilot.Prefix));
    private static IQueryable<Data.Product> PublishedIncludingPilot(KhatoonDbContext db) =>
        db.Products.AsNoTracking().Where(p => p.IsPublished && p.IsActive && !p.IsArchived
            && p.ProductCategories.Any(x => x.Category.IsActive && !x.Category.IsArchived)
            && p.Variants.Any(v => v.IsActive && !v.IsArchived && v.RetailPriceIrr > 0));

    private static IQueryable<Data.Product> WithDisplayData(IQueryable<Data.Product> query) =>
        query.Include(p => p.ProductCategories.Where(c => c.Category.IsActive && !c.Category.IsArchived))
                .ThenInclude(c => c.Category)
            .Include(p => p.Variants.Where(v => v.IsActive && !v.IsArchived && v.RetailPriceIrr > 0))
                .ThenInclude(v => v.InventoryBalances.Where(i => i.IsActive && !i.IsArchived
                    && i.Warehouse.IsActive && !i.Warehouse.IsArchived))
            .Include(p=>p.Brand)
            .AsSplitQuery();

    private static Product? Map(Data.Product p, string? categorySlug = null, bool includeSpecifications = false)
    {
        var links = p.ProductCategories.OrderBy(c => c.Category.SortOrder).ThenBy(c => c.CategoryId);
        var category = links.FirstOrDefault(c => c.Category.Slug == categorySlug) ?? links.FirstOrDefault();
        // Card/default detail selects the lowest actual unit at the product's
        // minimum order, not an unused seed/base price. Use one time snapshot.
        var now=DateTime.UtcNow;
        var tiers=p.Variants.ToDictionary(v=>v.Id,v=>PricingService.EffectiveTiers(v,now));
        long Unit(ProductVariant v)=>PricingService.SelectPriceIrr(v.RetailPriceIrr,tiers[v.Id],p.MinimumOrderQuantity);
        var variants = p.Variants.OrderBy(Unit).ThenBy(v => v.Id).ToList();
        var variant = variants.FirstOrDefault();
        if (category is null || variant is null) return null;
        var stock = variant.InventoryBalances.Sum(i => i.OnHandQuantity - i.ReservedQuantity);
        CatalogImage ToImage(ProductImage i)=>new(MediaStorage.PublicUrl(i.FileReference)!,MediaStorage.PublicUrl(i.DerivativeReference)??MediaStorage.PublicUrl(i.FileReference)!,
            string.IsNullOrWhiteSpace(i.AlternativeText)?p.PersianName:i.AlternativeText,i.DisplayOrder);
        var images=p.Images.Where(i=>MediaStorage.IsReference(i.FileReference)).OrderByDescending(i=>i.IsFeatured).ThenBy(i=>i.DisplayOrder).ThenBy(i=>i.Id).ToList();
        return new Product(new Category(category.Category.Slug, category.Category.DisplayName,MediaStorage.PublicUrl(CatalogMediaService.Thumb(category.Category.ImageReference))),
            p.Slug, p.PersianName, variant.Sku, Unit(variant),
            p.FullDescription ?? p.ShortDescription ?? "", stock, variants.Count,
            includeSpecifications ? p.Specifications.OrderBy(s => s.Id).Select(s => new ProductSpecificationInfo(s.Name,s.Value,s.Unit)).ToList() : null,
            includeSpecifications ? variants.Select(v => new CatalogVariantInfo(v.Id,v.Sku,v.Model,v.Color,v.Capacity,v.Power,v.Size,v.RetailPriceIrr,
                v.InventoryBalances.Sum(i=>i.OnHandQuantity-i.ReservedQuantity),v.AttributeValues.Where(a=>a.AttributeValue.IsActive&&!a.AttributeValue.IsArchived&&a.AttributeValue.Definition.IsActive&&!a.AttributeValue.Definition.IsArchived).OrderBy(a=>a.AttributeValue.Definition.Name).ThenBy(a=>a.AttributeValue.Value).Select(a=>a.AttributeValue.Definition.Name+": "+a.AttributeValue.Value).ToList(),
                tiers[v.Id],p.MinimumOrderQuantity)).ToList() : null,
            images.Select(ToImage).ToList(),
            p.Brand is {IsActive:true,IsArchived:false} b?new CatalogBrand(b.Name,MediaStorage.PublicUrl(CatalogMediaService.Thumb(b.LogoReference))):null,
            images.FirstOrDefault(i=>i.IsFeatured) is {} card?ToImage(card):null,
            includeSpecifications?images.Where(i=>!i.IsFeatured).Select(ToImage).ToList():null,
            includeSpecifications?p.Videos.Where(v=>VideoReferences.IsReference(v.FileReference)&&VideoReferences.IsReference(v.PosterReference))
                .OrderBy(v=>v.DisplayOrder).ThenBy(v=>v.Id).Select(v=>new CatalogVideo(VideoReferences.PublicUrl(v.FileReference)!,VideoReferences.PublicUrl(v.PosterReference)!,v.Title,v.DisplayOrder,v.DurationSeconds)).ToList():null,includeSpecifications?p.SeoTitle:null,includeSpecifications?p.SeoDescription:null,p.MinimumOrderQuantity);
    }

    public async Task<Product?> FindAsync(string slug, CancellationToken cancellationToken = default)
    {
        var query=Published(db);
        if(PaymentPilot.IsTestSlug(slug))
        {
            if(runtime?.Pilot is not {} pilot||contextAccessor?.HttpContext is not {} context||session is null||
               !pilot.Visible((await session.OwnerAsync(context))?.CustomerId,slug))return null;
            query=PublishedIncludingPilot(db).Where(p=>p.Variants.Count==1&&p.Variants.Any(v=>v.Id==pilot.VariantId));
        }
        var item = await WithDisplayData(query.Where(p => p.Slug == slug))
            .Include(p=>p.Images.Where(i=>i.IsActive&&!i.IsArchived).OrderByDescending(i=>i.IsFeatured).ThenBy(i=>i.DisplayOrder).ThenBy(i=>i.Id).Take(21))
            .Include(p=>p.Videos.Where(v=>v.IsActive&&!v.IsArchived).OrderBy(v=>v.DisplayOrder).ThenBy(v=>v.Id).Take(5))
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
        if(categories is not null)return categories;
        var rows=await db.Categories.AsNoTracking()
            .Where(x => x.IsActive && !x.IsArchived)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new {x.Id,x.ParentId,x.SortOrder,x.Slug,x.DisplayName,x.ImageReference}).ToListAsync(cancellationToken);
        return categories=rows.Select(x=>new Category(x.Slug,x.DisplayName,MediaStorage.PublicUrl(CatalogMediaService.Thumb(x.ImageReference)))
            {Id=x.Id,ParentId=x.ParentId,SortOrder=x.SortOrder}).ToList();
    }

    public async Task<IReadOnlyList<CatalogBrand>> GetBrandsAsync(CancellationToken cancellationToken=default)
    {
        var brands=await db.Brands.AsNoTracking().Where(b=>b.IsActive&&!b.IsArchived)
            .OrderBy(b=>b.Name).ThenBy(b=>b.Id).Take(24).Select(b=>new {b.Name,b.LogoReference}).ToListAsync(cancellationToken);
        return brands.Select(b=>new CatalogBrand(b.Name,MediaStorage.PublicUrl(CatalogMediaService.Thumb(b.LogoReference)))).ToList();
    }

    public async Task<CatalogPage> SearchPageAsync(string? query = null, string? categorySlug = null,
        int page = 1, int pageSize = 24, CancellationToken cancellationToken = default)
    {
        var q = Published(db);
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
        var now=DateTime.UtcNow;
        var (products,_,_) = await ReadCardsAsync(q.OrderBy(p=>p.PersianName).ThenBy(p=>p.Id).Skip((page-1)*pageSize).Take(pageSize),
            categorySlug,now,false,cancellationToken);
        return new CatalogPage(products,page,pageSize,count);
    }

    // Query all published candidates (not just the first normal catalog page).
    // The exact effective discount decision is shared with PricingService; load
    // small, ordered batches and stop as soon as the six-card section is full.
    public async Task<IReadOnlyList<Product>> GetTieredProductsAsync(CancellationToken cancellationToken=default)
    {
        const int limit=6,batchSize=32;
        var now=DateTime.UtcNow;
        var candidates=Published(db).Where(p=>p.Variants.Any(v=>v.IsActive&&!v.IsArchived&&v.RetailPriceIrr>0
            &&(v.InventoryBalances.Where(i=>i.IsActive&&!i.IsArchived&&i.Warehouse.IsActive&&!i.Warehouse.IsArchived)
                .Sum(i=>(long?)(i.OnHandQuantity-i.ReservedQuantity))??0)>p.MinimumOrderQuantity
            &&v.PriceTiers.Any(t=>t.IsActive&&!t.IsArchived&&t.PriceIrr>0&&t.MinimumQuantity>0
                &&(t.MaximumQuantity==null||t.MaximumQuantity>=t.MinimumQuantity)
                &&(t.ValidFromUtc==null||t.ValidFromUtc<=now)&&(t.ValidToUtc==null||t.ValidToUtc>=now))));
        var result=new List<Product>(limit);
        long after=0;
        while(result.Count<limit)
        {
            var (items,lastId,readCount)=await ReadCardsAsync(candidates.Where(p=>p.Id>after).OrderBy(p=>p.Id).Take(batchSize),
                null,now,true,cancellationToken);
            result.AddRange(items.Take(limit-result.Count));
            if(lastId is not long id||readCount<batchSize)break;
            after=id;
        }
        return result;
    }

    private static async Task<(IReadOnlyList<Product> Items,long? LastId,int ReadCount)> ReadCardsAsync(IQueryable<Data.Product> query,
        string? categorySlug,DateTime now,bool tierDiscovery,CancellationToken cancellationToken)
    {
        var items = await query.Select(p=>new
            {
                p.Id,p.Slug,p.PersianName,p.MinimumOrderQuantity,Description=p.FullDescription??p.ShortDescription??"",
                Category=p.ProductCategories.Where(c=>c.Category.IsActive&&!c.Category.IsArchived)
                    .OrderByDescending(c=>c.Category.Slug==categorySlug).ThenBy(c=>c.Category.SortOrder).ThenBy(c=>c.CategoryId)
                    .Select(c=>new {c.Category.Slug,c.Category.DisplayName,c.Category.ImageReference}).FirstOrDefault(),
                Variants=p.Variants.Where(v=>v.IsActive&&!v.IsArchived&&v.RetailPriceIrr>0)
                    .Select(v=>new{v.Id,v.Sku,v.RetailPriceIrr,Stock=v.InventoryBalances.Where(i=>i.IsActive&&!i.IsArchived&&i.Warehouse.IsActive&&!i.Warehouse.IsArchived)
                        .Sum(i=>(long?)(i.OnHandQuantity-i.ReservedQuantity))??0,
                        Tiers=v.PriceTiers.Where(t=>t.IsActive&&!t.IsArchived&&t.PriceIrr>0&&t.MinimumQuantity>0
                            &&(t.MaximumQuantity==null||t.MaximumQuantity>=t.MinimumQuantity)
                            &&(t.ValidFromUtc==null||t.ValidFromUtc<=now)&&(t.ValidToUtc==null||t.ValidToUtc>=now))
                            .Select(t=>new PriceTierInfo(t.MinimumQuantity,t.MaximumQuantity,t.PriceIrr,false)).ToList()}).ToList(),
                Card=p.Images.Where(i=>i.IsActive&&!i.IsArchived&&i.IsFeatured).OrderBy(i=>i.Id)
                    .Select(i=>new{i.FileReference,i.DerivativeReference,i.AlternativeText,i.DisplayOrder}).FirstOrDefault(),
                Brand=p.Brand!=null&&p.Brand.IsActive&&!p.Brand.IsArchived?new{p.Brand.Name,p.Brand.LogoReference}:null
            }).AsSplitQuery().ToListAsync(cancellationToken);
        var products=new List<Product>(items.Count);
        foreach(var p in items)
        {
            if(p.Category is null||p.Variants.Count==0)continue;
            var best=p.Variants.Where(v=>!tierDiscovery||PricingService.HasReachableLowerTierPrice(v.RetailPriceIrr,v.Tiers,p.MinimumOrderQuantity,v.Stock))
                .Select(v=>new {Variant=v,Unit=PricingService.SelectPriceIrr(v.RetailPriceIrr,v.Tiers,p.MinimumOrderQuantity)})
                .OrderBy(v=>v.Unit).ThenBy(v=>v.Variant.Id).FirstOrDefault();
            if(best is null)continue;
            CatalogImage? card=p.Card is {} image&&MediaStorage.IsReference(image.FileReference)
                ?new(MediaStorage.PublicUrl(image.FileReference)!,MediaStorage.PublicUrl(image.DerivativeReference)??MediaStorage.PublicUrl(image.FileReference)!,
                    string.IsNullOrWhiteSpace(image.AlternativeText)?p.PersianName:image.AlternativeText,image.DisplayOrder):null;
            var brand=p.Brand is {} b?new CatalogBrand(b.Name,MediaStorage.PublicUrl(CatalogMediaService.Thumb(b.LogoReference))):null;
            products.Add(new(new Category(p.Category.Slug,p.Category.DisplayName,MediaStorage.PublicUrl(CatalogMediaService.Thumb(p.Category.ImageReference))),
                p.Slug,p.PersianName,best.Variant.Sku,best.Unit,p.Description,best.Variant.Stock,p.Variants.Count,
                Images:card is null?[]:[card],Brand:brand,CardImage:card,MinimumOrderQuantity:p.MinimumOrderQuantity)
                {TierDiscoveryVariantId=tierDiscovery?best.Variant.Id:null});
        }
        return (products,items.LastOrDefault()?.Id,items.Count);
    }
}
