using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations
{
    // The two legacy SQL migrations already created all tables. This migration
    // reconciles only missing indexes and the price-tier check; no data is rewritten.
    public partial class ReconcileCatalogSchema : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.PriceTiers
                           WHERE MinimumQuantity <= 0
                              OR (MaximumQuantity IS NOT NULL AND MaximumQuantity < MinimumQuantity))
                    THROW 51001, 'Invalid price tier quantities exist. Review them before migrating.', 1;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PriceTier_Quantity",
                schema: "dbo",
                table: "PriceTiers",
                sql: "MinimumQuantity > 0 AND (MaximumQuantity IS NULL OR MaximumQuantity >= MinimumQuantity)");

            migrationBuilder.CreateIndex(
                name: "IX_AdminRoleClaims_RoleId",
                schema: "dbo",
                table: "AdminRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminUserClaims_UserId",
                schema: "dbo",
                table: "AdminUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminUserLogins_UserId",
                schema: "dbo",
                table: "AdminUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminUserRoles_RoleId",
                schema: "dbo",
                table: "AdminUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_Categories_ParentId",
                schema: "dbo",
                table: "Categories",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBalances_WarehouseId",
                schema: "dbo",
                table: "InventoryBalances",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_ProductVariantId",
                schema: "dbo",
                table: "InventoryTransactions",
                column: "ProductVariantId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_WarehouseId",
                schema: "dbo",
                table: "InventoryTransactions",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductCategories_CategoryId",
                schema: "dbo",
                table: "ProductCategories",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductImages_ProductId_DisplayOrder",
                schema: "dbo",
                table: "ProductImages",
                columns: new[] { "ProductId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_BrandId",
                schema: "dbo",
                table: "Products",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_IsPublished_IsActive_IsArchived",
                schema: "dbo",
                table: "Products",
                columns: new[] { "IsPublished", "IsActive", "IsArchived" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductSpecifications_ProductId",
                schema: "dbo",
                table: "ProductSpecifications",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductVariants_ProductId",
                schema: "dbo",
                table: "ProductVariants",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_VariantAttributeValues_AttributeValueId",
                schema: "dbo",
                table: "VariantAttributeValues",
                column: "AttributeValueId");

        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_VariantAttributeValues_AttributeValueId", schema: "dbo", table: "VariantAttributeValues");
            migrationBuilder.DropIndex(name: "IX_ProductVariants_ProductId", schema: "dbo", table: "ProductVariants");
            migrationBuilder.DropIndex(name: "IX_ProductSpecifications_ProductId", schema: "dbo", table: "ProductSpecifications");
            migrationBuilder.DropIndex(name: "IX_Products_IsPublished_IsActive_IsArchived", schema: "dbo", table: "Products");
            migrationBuilder.DropIndex(name: "IX_Products_BrandId", schema: "dbo", table: "Products");
            migrationBuilder.DropIndex(name: "IX_ProductImages_ProductId_DisplayOrder", schema: "dbo", table: "ProductImages");
            migrationBuilder.DropIndex(name: "IX_ProductCategories_CategoryId", schema: "dbo", table: "ProductCategories");
            migrationBuilder.DropIndex(name: "IX_InventoryTransactions_WarehouseId", schema: "dbo", table: "InventoryTransactions");
            migrationBuilder.DropIndex(name: "IX_InventoryTransactions_ProductVariantId", schema: "dbo", table: "InventoryTransactions");
            migrationBuilder.DropIndex(name: "IX_InventoryBalances_WarehouseId", schema: "dbo", table: "InventoryBalances");
            migrationBuilder.DropIndex(name: "IX_Categories_ParentId", schema: "dbo", table: "Categories");
            migrationBuilder.DropIndex(name: "IX_AdminUserRoles_RoleId", schema: "dbo", table: "AdminUserRoles");
            migrationBuilder.DropIndex(name: "IX_AdminUserLogins_UserId", schema: "dbo", table: "AdminUserLogins");
            migrationBuilder.DropIndex(name: "IX_AdminUserClaims_UserId", schema: "dbo", table: "AdminUserClaims");
            migrationBuilder.DropIndex(name: "IX_AdminRoleClaims_RoleId", schema: "dbo", table: "AdminRoleClaims");
            migrationBuilder.DropCheckConstraint(
                name: "CK_PriceTier_Quantity", schema: "dbo", table: "PriceTiers");
        }
    }
}
