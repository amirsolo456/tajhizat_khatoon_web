namespace Store.Data;

public abstract class AuditedEntity
{
    public long Id { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public bool IsActive { get; set; } = true;
    public bool IsArchived { get; set; }
}

public sealed class Category : AuditedEntity
{
    public string Slug { get; set; } = ""; public string DisplayName { get; set; } = "";
    public string? Description { get; set; } public string? ImageReference { get; set; }
    public int SortOrder { get; set; } public long? ParentId { get; set; }
    public Category? Parent { get; set; } public ICollection<Category> Children { get; } = [];
    public ICollection<ProductCategory> ProductCategories { get; } = [];
}
public sealed class Brand : AuditedEntity
{
    public string Name { get; set; } = ""; public string Slug { get; set; } = "";
    public string? Country { get; set; } public string? LogoReference { get; set; } public string? Description { get; set; }
    public ICollection<Product> Products { get; } = [];
}
public sealed class Product : AuditedEntity
{
    public string PersianName { get; set; } = ""; public string? EnglishName { get; set; }
    public string Slug { get; set; } = ""; public string? ShortDescription { get; set; } public string? FullDescription { get; set; }
    public long? BrandId { get; set; } public Brand? Brand { get; set; } public string? SeoTitle { get; set; } public string? SeoDescription { get; set; }
    public bool IsPublished { get; set; }
    public int MinimumOrderQuantity { get; set; } = 1;
    public ICollection<ProductCategory> ProductCategories { get; } = []; public ICollection<ProductVariant> Variants { get; } = [];
    public ICollection<ProductImage> Images { get; } = []; public ICollection<ProductVideo> Videos { get; } = []; public ICollection<ProductSpecification> Specifications { get; } = [];
}
public sealed class ProductCategory { public long ProductId { get; set; } public Product Product { get; set; } = null!; public long CategoryId { get; set; } public Category Category { get; set; } = null!; }
public sealed class ProductVariant : AuditedEntity
{
    public long ProductId { get; set; } public Product Product { get; set; } = null!; public string Sku { get; set; } = ""; public string? Model { get; set; }
    public string? Color { get; set; } public string? Capacity { get; set; } public string? Power { get; set; } public string? Size { get; set; }
    public long RetailPriceIrr { get; set; } public string? ImageAlternativeText { get; set; }
    public ICollection<VariantAttributeValue> AttributeValues { get; } = []; public ICollection<InventoryBalance> InventoryBalances { get; } = []; public ICollection<PriceTier> PriceTiers { get; } = [];
}
public sealed class ProductImage : AuditedEntity { public long ProductId { get; set; } public Product Product { get; set; } = null!; public string FileReference { get; set; } = ""; public string? AlternativeText { get; set; } public int DisplayOrder { get; set; } public bool IsFeatured { get; set; } public string? DerivativeReference { get; set; } }
public sealed class ProductVideo : AuditedEntity
{
    public long ProductId {get;set;} public Product Product {get;set;}=null!;
    public string FileReference {get;set;}=""; public string PosterReference {get;set;}="";
    public string Title {get;set;}=""; public int DisplayOrder {get;set;}
    public int DurationSeconds {get;set;} public int PixelWidth {get;set;} public int PixelHeight {get;set;} public long SizeBytes {get;set;}
}
public sealed class AttributeDefinition : AuditedEntity { public string Name { get; set; } = ""; public string Slug { get; set; } = ""; public ICollection<AttributeValue> Values { get; } = []; }
public sealed class AttributeValue : AuditedEntity { public long AttributeDefinitionId { get; set; } public AttributeDefinition Definition { get; set; } = null!; public string Value { get; set; } = ""; public ICollection<VariantAttributeValue> Variants { get; } = []; }
public sealed class ProductSpecification : AuditedEntity { public long ProductId { get; set; } public Product Product { get; set; } = null!; public string Name { get; set; } = ""; public string Value { get; set; } = ""; public string? Unit { get; set; } }
public sealed class VariantAttributeValue { public long ProductVariantId { get; set; } public ProductVariant Variant { get; set; } = null!; public long AttributeValueId { get; set; } public AttributeValue AttributeValue { get; set; } = null!; }
public sealed class PriceTier : AuditedEntity { public long ProductVariantId { get; set; } public ProductVariant Variant { get; set; } = null!; public long PriceIrr { get; set; } public int MinimumQuantity { get; set; } public int? MaximumQuantity { get; set; } public DateTime? ValidFromUtc { get; set; } public DateTime? ValidToUtc { get; set; } }
public sealed class Warehouse : AuditedEntity { public string Name { get; set; } = ""; public string Code { get; set; } = ""; public ICollection<InventoryBalance> Balances { get; } = []; public ICollection<InventoryTransaction> Transactions { get; } = []; }
public sealed class InventoryBalance : AuditedEntity { public long ProductVariantId { get; set; } public ProductVariant Variant { get; set; } = null!; public long WarehouseId { get; set; } public Warehouse Warehouse { get; set; } = null!; public long OnHandQuantity { get; set; } public long ReservedQuantity { get; set; } public byte[] RowVersion { get; set; } = []; }
public sealed class InventoryTransaction : AuditedEntity { public long ProductVariantId { get; set; } public ProductVariant Variant { get; set; } = null!; public long WarehouseId { get; set; } public Warehouse Warehouse { get; set; } = null!; public long QuantityDelta { get; set; } public string TransactionType { get; set; } = "Adjustment"; public string? Reference { get; set; } }