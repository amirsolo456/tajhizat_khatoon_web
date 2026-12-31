using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddDeliveryMethods : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DeliveryMethods",
            schema: "dbo",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                FeeIrr = table.Column<long>(type: "bigint", nullable: true),
                ZeroFeeConfirmed = table.Column<bool>(type: "bit", nullable: false),
                Nationwide = table.Column<bool>(type: "bit", nullable: false),
                IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                SortOrder = table.Column<int>(type: "int", nullable: false),
                Instructions = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ModifiedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ModifiedByAdminId = table.Column<long>(type: "bigint", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeliveryMethods", x => x.Id);
                table.CheckConstraint("CK_DeliveryMethods_Name", "LEN([Name]) BETWEEN 2 AND 100");
                table.CheckConstraint("CK_DeliveryMethods_KindFee", "(([Kind] = 1 AND [FeeIrr] IS NOT NULL AND [FeeIrr] >= 0 AND (([FeeIrr] = 0 AND [ZeroFeeConfirmed] = 1) OR ([FeeIrr] > 0 AND [ZeroFeeConfirmed] = 0))) OR ([Kind] = 2 AND [FeeIrr] IS NOT NULL AND [FeeIrr] = 0 AND [ZeroFeeConfirmed] = 1) OR ([Kind] = 3 AND [FeeIrr] IS NULL AND [ZeroFeeConfirmed] = 0))");
                table.CheckConstraint("CK_DeliveryMethods_Sort", "[SortOrder] BETWEEN 0 AND 10000");
                table.CheckConstraint("CK_DeliveryMethods_Pickup", "[Kind] <> 2 OR [IsEnabled] = 0 OR ([Instructions] IS NOT NULL AND LEN([Instructions]) > 0)");
                table.ForeignKey("FK_DeliveryMethods_AdminUsers", x => x.ModifiedByAdminId, "AdminUsers", principalColumn: "Id", principalSchema: "dbo", onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.CreateTable(
            name: "DeliveryCoverages",
            schema: "dbo",
            columns: table => new
            {
                DeliveryMethodId = table.Column<long>(type: "bigint", nullable: false),
                ProvinceKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                CityKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ProvinceName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                CityName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeliveryCoverages", x => new { x.DeliveryMethodId, x.ProvinceKey, x.CityKey });
                table.CheckConstraint("CK_DeliveryCoverages_Names", "LEN([ProvinceKey]) BETWEEN 1 AND 100 AND LEN([ProvinceName]) BETWEEN 1 AND 100 AND (([CityKey] = N'' AND [CityName] IS NULL) OR (LEN([CityKey]) BETWEEN 1 AND 100 AND [CityName] IS NOT NULL AND LEN([CityName]) BETWEEN 1 AND 100))");
                table.ForeignKey("FK_DeliveryCoverages_DeliveryMethods", x => x.DeliveryMethodId, "DeliveryMethods", principalColumn: "Id", principalSchema: "dbo", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(name: "IX_DeliveryMethods_Name", schema: "dbo", table: "DeliveryMethods", column: "Name", unique: true);
        migrationBuilder.CreateIndex(name: "IX_DeliveryMethods_IsEnabled_SortOrder", schema: "dbo", table: "DeliveryMethods", columns: new[] { "IsEnabled", "SortOrder" });
        migrationBuilder.CreateIndex(name: "IX_DeliveryMethods_ModifiedByAdminId", schema: "dbo", table: "DeliveryMethods", column: "ModifiedByAdminId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Do not silently erase configured methods or delivery coverage.
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.DeliveryMethods) OR EXISTS (SELECT 1 FROM dbo.DeliveryCoverages) THROW 51000, 'Delivery settings exist; downgrade requires reviewed data preservation.', 1;");
        migrationBuilder.DropTable(name: "DeliveryCoverages", schema: "dbo");
        migrationBuilder.DropTable(name: "DeliveryMethods", schema: "dbo");
    }
}
