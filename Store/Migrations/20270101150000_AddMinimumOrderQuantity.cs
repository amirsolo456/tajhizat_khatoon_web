using Microsoft.EntityFrameworkCore.Migrations;
namespace Store.Migrations;
public partial class AddMinimumOrderQuantity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("MinimumOrderQuantity","Products","int",schema:"dbo",nullable:false,defaultValue:1);
        migrationBuilder.AddCheckConstraint("CK_Products_MinimumOrderQuantity","Products","[MinimumOrderQuantity] > 0","dbo");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS(SELECT 1 FROM dbo.Products WHERE MinimumOrderQuantity <> 1) THROW 51000, 'Product minimum order policy exists; downgrade forbidden.', 1;");
        migrationBuilder.DropCheckConstraint("CK_Products_MinimumOrderQuantity","Products","dbo");
        migrationBuilder.DropColumn("MinimumOrderQuantity","Products","dbo");
    }
}
