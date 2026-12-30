using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Store.Data;

public sealed class KhatoonDbContext(DbContextOptions<KhatoonDbContext> options) : IdentityDbContext<AdminUser, AdminRole, long>(options)
{
    public DbSet<Category> Categories => Set<Category>(); public DbSet<Brand> Brands => Set<Brand>(); public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>(); public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>(); public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>(); public DbSet<AttributeValue> AttributeValues => Set<AttributeValue>(); public DbSet<ProductSpecification> ProductSpecifications => Set<ProductSpecification>();
    public DbSet<VariantAttributeValue> VariantAttributeValues => Set<VariantAttributeValue>(); public DbSet<PriceTier> PriceTiers => Set<PriceTier>(); public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>(); public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();

    public DbSet<HomepageProductPlacement> HomepageProductPlacements => Set<HomepageProductPlacement>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<AdminUser>().ToTable("AdminUsers"); b.Entity<AdminRole>().ToTable("AdminRoles");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<long>>().ToTable("AdminUserClaims");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<long>>().ToTable("AdminUserLogins");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<long>>().ToTable("AdminUserTokens");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<long>>().ToTable("AdminRoleClaims");
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<long>>().ToTable("AdminUserRoles");
        b.Entity<Category>().ToTable("Categories").HasKey(x => x.Id); b.Entity<Category>().HasIndex(x => x.Slug).IsUnique(); b.Entity<Category>().Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        b.Entity<Category>().HasOne(x => x.Parent).WithMany(x => x.Children).HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Brand>().ToTable("Brands"); b.Entity<Brand>().HasIndex(x => x.Slug).IsUnique(); b.Entity<Brand>().Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Entity<Product>().ToTable("Products"); b.Entity<Product>().HasIndex(x => x.Slug).IsUnique(); b.Entity<Product>().Property(x => x.PersianName).HasMaxLength(300).IsRequired(); b.Entity<Product>().HasOne(x => x.Brand).WithMany(x => x.Products).HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Product>().HasIndex(x => new { x.IsPublished, x.IsActive, x.IsArchived });
        b.Entity<ProductCategory>().ToTable("ProductCategories").HasKey(x => new { x.ProductId, x.CategoryId }); b.Entity<ProductCategory>().HasOne(x => x.Product).WithMany(x => x.ProductCategories).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.NoAction); b.Entity<ProductCategory>().HasOne(x => x.Category).WithMany(x => x.ProductCategories).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ProductVariant>().ToTable("ProductVariants"); b.Entity<ProductVariant>().HasIndex(x => x.Sku).IsUnique(); b.Entity<ProductVariant>().Property(x => x.RetailPriceIrr).HasColumnType("bigint"); b.Entity<ProductVariant>().HasOne(x => x.Product).WithMany(x => x.Variants).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ProductImage>().ToTable("ProductImages"); b.Entity<ProductImage>().HasIndex(x => new { x.ProductId, x.DisplayOrder });
        b.Entity<AttributeDefinition>().ToTable("AttributeDefinitions"); b.Entity<AttributeDefinition>().HasIndex(x => x.Slug).IsUnique(); b.Entity<AttributeValue>().ToTable("AttributeValues"); b.Entity<AttributeValue>().Property(x => x.Value).HasMaxLength(200).IsRequired(); b.Entity<AttributeValue>().HasIndex(x => new { x.AttributeDefinitionId, x.Value }).IsUnique();
        b.Entity<ProductSpecification>().ToTable("ProductSpecifications"); b.Entity<VariantAttributeValue>().ToTable("VariantAttributeValues").HasKey(x => new { x.ProductVariantId, x.AttributeValueId });
        b.Entity<PriceTier>().ToTable("PriceTiers"); b.Entity<PriceTier>().HasIndex(x => new { x.ProductVariantId, x.MinimumQuantity }).IsUnique(); b.Entity<PriceTier>().HasCheckConstraint("CK_PriceTier_Quantity", "MinimumQuantity > 0 AND (MaximumQuantity IS NULL OR MaximumQuantity >= MinimumQuantity)");
        b.Entity<Warehouse>().ToTable("Warehouses"); b.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique(); b.Entity<InventoryBalance>().ToTable("InventoryBalances"); b.Entity<InventoryBalance>().HasKey(x => new { x.ProductVariantId, x.WarehouseId }); b.Entity<InventoryBalance>().Property(x => x.RowVersion).IsRowVersion(); b.Entity<InventoryBalance>().HasCheckConstraint("CK_InventoryBalance_Quantities", "OnHandQuantity >= 0 AND ReservedQuantity >= 0 AND ReservedQuantity <= OnHandQuantity");
        b.Entity<InventoryTransaction>().ToTable("InventoryTransactions");
        b.Entity<HomepageProductPlacement>(placement =>
        {
            placement.ToTable("HomepageProductPlacements", table =>
            {
                table.HasCheckConstraint("CK_HomepageProductPlacements_Group", "[Group] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_HomepageProductPlacements_Order", "[SortOrder] >= 0 AND [SortOrder] < 8");
            });
            placement.HasKey(x => new { x.Group, x.ProductId });
            placement.HasIndex(x => new { x.Group, x.SortOrder }).IsUnique();
            placement.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });
        foreach (var e in b.Model.GetEntityTypes().Where(x => typeof(AuditedEntity).IsAssignableFrom(x.ClrType))) { e.FindProperty(nameof(AuditedEntity.Id))!.SetColumnType("bigint"); e.FindProperty(nameof(AuditedEntity.CreatedUtc))!.SetColumnType("datetime2"); e.FindProperty(nameof(AuditedEntity.ModifiedUtc))!.SetColumnType("datetime2"); }
    }
    public override int SaveChanges() { Stamp(); return base.SaveChanges(); }
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) { Stamp(); return base.SaveChangesAsync(cancellationToken); }
    private void Stamp() { foreach (var e in ChangeTracker.Entries<AuditedEntity>().Where(x => x.State is EntityState.Added or EntityState.Modified)) e.Entity.ModifiedUtc = DateTime.UtcNow; }
}