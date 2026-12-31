using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddProductReviews : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProductReviews",
            schema: "dbo",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ProductId = table.Column<long>(type: "bigint", nullable: false),
                CustomerId = table.Column<long>(type: "bigint", nullable: false),
                Rating = table.Column<int>(type: "int", nullable: false),
                Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                PublicConsent = table.Column<bool>(type: "bit", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                SubmittedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ModifiedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ModeratedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                FeaturedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModeratedByAdminId = table.Column<long>(type: "bigint", nullable: true),
                ModerationReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductReviews", x => x.Id);
                table.CheckConstraint("CK_ProductReviews_Rating", "[Rating] BETWEEN 1 AND 5");
                table.CheckConstraint("CK_ProductReviews_Status", "[Status] IN (1, 2, 3, 4) AND ([FeaturedUtc] IS NULL OR ([Status] = 2 AND [PublicConsent] = 1))");
                table.CheckConstraint("CK_ProductReviews_Text", "LEN([Text]) BETWEEN 10 AND 1000");
                table.ForeignKey("FK_ProductReviews_Customers", x => x.CustomerId, "Customers", principalColumn: "Id", principalSchema: "dbo", onDelete: ReferentialAction.NoAction);
                table.ForeignKey("FK_ProductReviews_Products", x => x.ProductId, "Products", principalColumn: "Id", principalSchema: "dbo", onDelete: ReferentialAction.NoAction);
                table.ForeignKey("FK_ProductReviews_AdminUsers", x => x.ModeratedByAdminId, "AdminUsers", principalColumn: "Id", principalSchema: "dbo", onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.CreateIndex(name: "IX_ProductReviews_CustomerId_ProductId", schema: "dbo", table: "ProductReviews", columns: new[] { "CustomerId", "ProductId" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_ProductReviews_ProductId_Status_SubmittedUtc", schema: "dbo", table: "ProductReviews", columns: new[] { "ProductId", "Status", "SubmittedUtc" });
        migrationBuilder.CreateIndex(name: "IX_ProductReviews_Status_FeaturedUtc", schema: "dbo", table: "ProductReviews", columns: new[] { "Status", "FeaturedUtc" });
        migrationBuilder.CreateIndex(name: "IX_ProductReviews_ModeratedByAdminId", schema: "dbo", table: "ProductReviews", column: "ModeratedByAdminId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never silently erase genuine customer feedback or moderation history.
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.ProductReviews) THROW 51000, 'Product reviews exist; downgrade requires reviewed data preservation.', 1;");
        migrationBuilder.DropTable(name: "ProductReviews", schema: "dbo");
    }
}
