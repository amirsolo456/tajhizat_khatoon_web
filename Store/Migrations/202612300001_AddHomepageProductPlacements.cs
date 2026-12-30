using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Store.Migrations;

[DbContext(typeof(Store.Data.KhatoonDbContext))]
[Migration("202612300001_AddHomepageProductPlacements")]
public partial class AddHomepageProductPlacements : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.CreateTable(
            name: "HomepageProductPlacements",
            columns: table => new
            {
                Group = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<long>(type: "bigint", nullable: false),
                SortOrder = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HomepageProductPlacements", x => new { x.Group, x.ProductId });
                table.ForeignKey("FK_HomepageProductPlacements_Products", x => x.ProductId, "Products", "Id", onDelete: ReferentialAction.Cascade);
                table.CheckConstraint("CK_HomepageProductPlacements_Group", "[Group] IN (1, 2, 3)");
                table.CheckConstraint("CK_HomepageProductPlacements_Order", "[SortOrder] >= 0 AND [SortOrder] < 8");
            });
        m.CreateIndex(
            name: "IX_HomepageProductPlacements_Group_SortOrder",
            table: "HomepageProductPlacements",
            columns: new[] { "Group", "SortOrder" },
            unique: true);
        m.CreateIndex(
            name: "IX_HomepageProductPlacements_ProductId",
            table: "HomepageProductPlacements",
            column: "ProductId");
    }

    protected override void Down(MigrationBuilder m) => m.DropTable("HomepageProductPlacements");
}
