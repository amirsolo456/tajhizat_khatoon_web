using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using ProductEntity = Store.Data.Product;

namespace Store.Services;

public sealed record AdminCatalogOption(long Id, string Name, bool Eligible);
public sealed record CatalogAdminError(string Field, string Message);
public sealed record CatalogAdminResult(long? Id, IReadOnlyList<CatalogAdminError> Errors, string? Sku = null)
{
    public bool Succeeded => Errors.Count == 0;
    public static CatalogAdminResult Ok(long id, string? sku = null) => new(id, [], sku);
    public static CatalogAdminResult Reject(string field, string message) => new(null, [new(field, message)]);
}

// Only these fields may be bound from the administration form.
public sealed class ProductEditorInput
{
    [Required(ErrorMessage = "نام فارسی ضروری است."), StringLength(300, ErrorMessage = "نام فارسی حداکثر ۳۰۰ نویسه است.")]
    public string PersianName { get; set; } = "";
    [StringLength(300, ErrorMessage = "نام انگلیسی حداکثر ۳۰۰ نویسه است.")] public string? EnglishName { get; set; }
    [Required(ErrorMessage = "نامک ضروری است."), StringLength(200, ErrorMessage = "نامک حداکثر ۲۰۰ نویسه است.")] public string Slug { get; set; } = "";
    public long? BrandId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "حداقل تعداد سفارش باید عدد صحیح مثبت باشد.")] public int? MinimumOrderQuantity { get; set; }
    public List<long> CategoryIds { get; set; } = [];
    // Legacy create clients may still submit one category.
    public long CategoryId { get; set; }
    [StringLength(1000, ErrorMessage = "توضیح کوتاه حداکثر ۱۰۰۰ نویسه است.")] public string? ShortDescription { get; set; }
    [StringLength(4000, ErrorMessage = "توضیحات حداکثر ۴۰۰۰ نویسه است.")] public string? Description { get; set; }
    [StringLength(300, ErrorMessage = "عنوان سئو حداکثر ۳۰۰ نویسه است.")] public string? SeoTitle { get; set; }
    [StringLength(1000, ErrorMessage = "توضیح سئو حداکثر ۱۰۰۰ نویسه است.")] public string? SeoDescription { get; set; }
    [StringLength(200, ErrorMessage = "کد کالا حداکثر ۲۰۰ نویسه است.")] public string? Sku { get; set; }
    public decimal RetailPriceToman { get; set; }
    public long Revision { get; set; }
}

public sealed record ProductEditorSnapshot(ProductEditorInput Input, string Status, IReadOnlyList<string> Skus);

public sealed class CatalogAdminService(KhatoonDbContext db)
{
    public async Task<IReadOnlyList<AdminCatalogOption>> CategoriesAsync(CancellationToken ct) =>
        await db.Categories.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new AdminCatalogOption(x.Id, x.DisplayName, x.IsActive && !x.IsArchived)).ToListAsync(ct);

    public async Task<IReadOnlyList<AdminCatalogOption>> BrandsAsync(CancellationToken ct) =>
        await db.Brands.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new AdminCatalogOption(x.Id, x.Name, x.IsActive && !x.IsArchived)).ToListAsync(ct);

    public static string Status(bool active, bool published, bool archived) =>
        archived ? "archived" : !active ? "inactive" : published ? "published" : "draft";

    public static string StatusLabel(string status) => status switch
    {
        "archived" => "بایگانی‌شده", "inactive" => "غیرفعال", "published" => "منتشرشده", _ => "پیش‌نویس"
    };

    public async Task<ProductEditorSnapshot?> GetAsync(long id, CancellationToken ct)
    {
        var p = await db.Products.AsNoTracking().Include(x => x.ProductCategories).Include(x => x.Variants)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return null;
        return new(new ProductEditorInput
        {
            PersianName = p.PersianName, EnglishName = p.EnglishName, Slug = p.Slug, BrandId = p.BrandId,
            MinimumOrderQuantity = p.MinimumOrderQuantity, CategoryIds = p.ProductCategories.Select(x => x.CategoryId).ToList(),
            ShortDescription = p.ShortDescription, Description = p.FullDescription, SeoTitle = p.SeoTitle,
            SeoDescription = p.SeoDescription, Revision = p.ModifiedUtc.Ticks
        }, Status(p.IsActive, p.IsPublished, p.IsArchived), p.Variants.OrderBy(x => x.Id).Select(x => x.Sku).ToList());
    }

    public Task<CatalogAdminResult> CreateAsync(ProductEditorInput input, CancellationToken ct) => SaveAsync(null, input, ct);
    public Task<CatalogAdminResult> EditAsync(long id, ProductEditorInput input, CancellationToken ct) => SaveAsync(id, input, ct);

    private Task<CatalogAdminResult> SaveAsync(long? id, ProductEditorInput input, CancellationToken ct)
        => CatalogSku.SaveAsync(db,id is null&&string.IsNullOrWhiteSpace(input.Sku),
            ()=>SaveAttemptAsync(id,input,ct),ct);

    private async Task<CatalogAdminResult> SaveAttemptAsync(long? id, ProductEditorInput input, CancellationToken ct)
    {
        // Serialize related changes and preserve existing explicit SKU validation.
        // Automatically generated codes rely on the unique index, avoiding range
        // locks on speculative random candidates during concurrent inserts.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        ProductEntity? p = id.HasValue ? await db.Products.Include(x => x.ProductCategories)
            .Include(x => x.Variants).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id.Value, ct) : null;
        if (id.HasValue && p is null) return CatalogAdminResult.Reject("", "محصول پیدا نشد.");
        if (p is not null && (p.IsArchived || input.Revision != p.ModifiedUtc.Ticks))
            return CatalogAdminResult.Reject("", "محصول بایگانی شده یا تغییر کرده است. صفحه را دوباره باز کنید.");
        var errors = new List<CatalogAdminError>();
        void Error(string field, string message) => errors.Add(new(field, message));
        var annotations = new List<ValidationResult>();
        Validator.TryValidateObject(input, new ValidationContext(input), annotations, true);
        foreach (var e in annotations) Error(e.MemberNames.FirstOrDefault() ?? "", e.ErrorMessage ?? "مقدار نامعتبر است.");
        var name = input.PersianName?.Trim() ?? "";
        var slug = CatalogRules.Slug(input.Slug);
        var generatedSku = p is null && string.IsNullOrWhiteSpace(input.Sku);
        var sku = generatedSku ? CatalogSku.Generate() : CatalogRules.Sku(input.Sku);
        if (name.Length == 0) Error(nameof(input.PersianName), "نام محصول ضروری است.");
        if (!CatalogRules.IsValidSlug(slug)) Error(nameof(input.Slug), "نامک نامعتبر است.");
        // No historical publication flag exists; keep every persisted URL stable, even after unpublishing.
        if (p is not null && !string.Equals(p.Slug, input.Slug, StringComparison.Ordinal))
            Error(nameof(input.Slug), "تغییر نشانی یک محصول ثبت‌شده مجاز نیست.");
        if (p is null && await db.Products.AnyAsync(x => x.Slug == slug, ct))
            Error(nameof(input.Slug), "این نامک قبلاً استفاده شده است.");
        var ids = input.CategoryIds.Distinct().ToList();
        if (ids.Count == 0 && input.CategoryId > 0) ids.Add(input.CategoryId);
        if (ids.Count > 100) Error(nameof(input.CategoryIds), "حداکثر ۱۰۰ دسته انتخاب کنید.");
        var selected = await db.Categories.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var oldIds = p?.ProductCategories.Select(x => x.CategoryId).ToHashSet() ?? [];
        if (selected.Count != ids.Count || !selected.Any(x => x.IsActive && !x.IsArchived)
            || selected.Any(x => (!x.IsActive || x.IsArchived) && !oldIds.Contains(x.Id)))
            Error(nameof(input.CategoryIds), "حداقل یک دسته فعال و معتبر انتخاب کنید.");
        if (input.BrandId.HasValue && input.BrandId != p?.BrandId && !await db.Brands.AnyAsync(x => x.Id == input.BrandId && x.IsActive && !x.IsArchived, ct))
            Error(nameof(input.BrandId), "برند انتخابی معتبر نیست.");
        long retailIrr=0;
        if (p is null)
        {
            if (!CatalogRules.IsValidSku(sku)) Error(nameof(input.Sku), "کد کالا نامعتبر است.");
            if (!generatedSku && await db.ProductVariants.AnyAsync(x => x.Sku == sku, ct)) Error(nameof(input.Sku), "این کد کالا قبلاً ثبت شده است.");
            try { retailIrr=PricingService.PositiveIrr(input.RetailPriceToman); } catch(ArgumentOutOfRangeException) { Error(nameof(input.RetailPriceToman),"قیمت باید مثبت، در محدوده مجاز و با دقت یک ریال باشد."); }
        }
        if (errors.Count != 0) return new(null, errors);
        if (p is null)
        {
            p = new ProductEntity { Slug = slug, IsPublished = false };
            p.Variants.Add(new ProductVariant { Sku = sku, RetailPriceIrr = retailIrr });
            db.Products.Add(p);
        }
        p.MinimumOrderQuantity = input.MinimumOrderQuantity ?? p.MinimumOrderQuantity;
            p.PersianName = name; p.EnglishName = Clean(input.EnglishName); p.BrandId = input.BrandId;
        p.ShortDescription = Clean(input.ShortDescription); p.FullDescription = Clean(input.Description);
        p.SeoTitle = Clean(input.SeoTitle); p.SeoDescription = Clean(input.SeoDescription);
        foreach (var link in p.ProductCategories.Where(x => !ids.Contains(x.CategoryId)).ToList())
            db.ProductCategories.Remove(link);
        foreach (var categoryId in ids.Where(x => !oldIds.Contains(x)))
            p.ProductCategories.Add(new ProductCategory { CategoryId = categoryId });
        p.ModifiedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return CatalogAdminResult.Ok(p.Id, id is null ? sku : null);
    }

    public async Task<CatalogAdminResult> TransitionAsync(long id, long revision, string action, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var p = await db.Products.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return CatalogAdminResult.Reject("", "محصول پیدا نشد.");
            if (p.ModifiedUtc.Ticks != revision) return CatalogAdminResult.Reject("", "محصول تغییر کرده است. دوباره تلاش کنید.");
            switch (action)
            {
                case "publish" when p.IsActive && !p.IsArchived && !p.IsPublished:
                    var active = await db.ProductVariants.AsNoTracking().Where(v => v.ProductId == id && v.IsActive && !v.IsArchived).ToListAsync(ct);
                    if (!CatalogRules.IsValidSlug(p.Slug) || !await db.ProductCategories.AnyAsync(x => x.ProductId == id && x.Category.IsActive && !x.Category.IsArchived, ct)
                        || active.Count == 0 || active.Any(v => v.RetailPriceIrr <= 0 || !CatalogRules.IsValidSku(v.Sku)))
                        return CatalogAdminResult.Reject("", "برای انتشار، نامک معتبر، دسته فعال و تنوع فعال با کد و قیمت معتبر ضروری است.");
                    // The database enforces unique slug and SKU across all rows, including archived ones.
                    p.IsPublished = true; break;
                case "unpublish" when p.IsPublished && !p.IsArchived: p.IsPublished = false; break;
                case "deactivate" when p.IsActive && !p.IsArchived: p.IsActive = false; p.IsPublished = false; break;
                case "activate" when !p.IsActive && !p.IsArchived: p.IsActive = true; p.IsPublished = false; break;
                case "archive" when !p.IsArchived: p.IsArchived = true; p.IsActive = false; p.IsPublished = false; break;
                case "restore" when p.IsArchived: p.IsArchived = false; p.IsActive = true; p.IsPublished = false; break;
                default: return CatalogAdminResult.Reject("", "این عملیات در وضعیت فعلی مجاز نیست.");
            }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return CatalogAdminResult.Ok(id);
        }
        catch (DbUpdateException) { return CatalogAdminResult.Reject("", "تغییر وضعیت انجام نشد. دوباره تلاش کنید."); }
        catch (SqlException) { return CatalogAdminResult.Reject("", "تغییر وضعیت انجام نشد. دوباره تلاش کنید."); }
    }

    public async Task<CatalogAdminResult> DuplicateAsync(long id, long revision, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var source = await db.Products.AsNoTracking().Include(x => x.ProductCategories).Include(x => x.Specifications)
                .Include(x => x.Variants).ThenInclude(x => x.AttributeValues).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (source is null || source.IsArchived || source.ModifiedUtc.Ticks != revision)
                return CatalogAdminResult.Reject("", "محصول قابل تکثیر نیست یا تغییر کرده است.");
            var suffix = "-copy-" + Guid.NewGuid().ToString("N")[..10];
            var copy = new ProductEntity { PersianName = TrimLength(source.PersianName, 290) + " (کپی)", EnglishName = source.EnglishName,
                Slug = TrimLength(source.Slug, 200 - suffix.Length).TrimEnd('-') + suffix,
                BrandId = source.BrandId, ShortDescription = source.ShortDescription, FullDescription = source.FullDescription,
                SeoTitle = source.SeoTitle, SeoDescription = source.SeoDescription, MinimumOrderQuantity = source.MinimumOrderQuantity, IsPublished = false };
            foreach (var link in source.ProductCategories) copy.ProductCategories.Add(new() { CategoryId = link.CategoryId });
            foreach (var spec in source.Specifications.Where(x => !x.IsArchived)) copy.Specifications.Add(new() { Name = spec.Name, Value = spec.Value, Unit = spec.Unit, IsActive = spec.IsActive });
            foreach (var variant in source.Variants.Where(x => !x.IsArchived))
            {
                var v = new ProductVariant { Sku = TrimLength(variant.Sku, 200 - suffix.Length).TrimEnd('-', '.', '_') + suffix.ToUpperInvariant(),
                    Model = variant.Model, Color = variant.Color, Capacity = variant.Capacity, Power = variant.Power, Size = variant.Size,
                    RetailPriceIrr = variant.RetailPriceIrr, IsActive = variant.IsActive, ImageAlternativeText = variant.ImageAlternativeText };
                foreach (var attr in variant.AttributeValues) v.AttributeValues.Add(new() { AttributeValueId = attr.AttributeValueId });
                copy.Variants.Add(v);
            }
            // No stock, movement history, tiers, or physical image references are copied.
            db.Products.Add(copy); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return CatalogAdminResult.Ok(copy.Id);
        }
        catch (DbUpdateException) { return CatalogAdminResult.Reject("", "تکثیر محصول انجام نشد. دوباره تلاش کنید."); }
        catch (SqlException) { return CatalogAdminResult.Reject("", "تکثیر محصول انجام نشد. دوباره تلاش کنید."); }
    }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string TrimLength(string value, int length) => value.Length > length ? value[..length] : value;
}
