using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddOrderDeliverySnapshots : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"OrderDeliverySnapshots",schema:"dbo",columns: table => new
        {
            AddressId=table.Column<long>(type:"bigint",nullable:false),
            AddressRevision=table.Column<string>(type:"varchar(12)",maxLength:12,unicode:false,nullable:false),
            ApprovalDigest=table.Column<string>(type:"varchar(64)",maxLength:64,unicode:false,nullable:false),
            CityKey=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            DeliveryFeeIrr=table.Column<long>(type:"bigint",nullable:false),
            GoodsIrr=table.Column<long>(type:"bigint",nullable:false),
            Instructions=table.Column<string>(type:"nvarchar(300)",maxLength:300,nullable:true),
            Kind=table.Column<byte>(type:"tinyint",nullable:false),
            MethodId=table.Column<long>(type:"bigint",nullable:false),
            MethodRevision=table.Column<string>(type:"varchar(12)",maxLength:12,unicode:false,nullable:false),
            MethodTitle=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            OrderId=table.Column<long>(type:"bigint",nullable:false),
            PayableIrr=table.Column<long>(type:"bigint",nullable:false),
            ProvinceKey=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            QuoteExpiresUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            QuoteIssuedUtc=table.Column<DateTime>(type:"datetime2",nullable:false)
        },constraints: table=>
        {
            table.PrimaryKey("PK_OrderDeliverySnapshots",x=>x.OrderId);
            table.CheckConstraint("CK_OrderDeliverySnapshots_Amount","[GoodsIrr] > 0 AND [DeliveryFeeIrr] >= 0 AND [PayableIrr] > 0 AND CONVERT(decimal(38,0),[GoodsIrr])+[DeliveryFeeIrr]=[PayableIrr] AND [PayableIrr] <= 1000000000");
            table.CheckConstraint("CK_OrderDeliverySnapshots_Kind","([Kind] = 1 OR ([Kind] = 2 AND [DeliveryFeeIrr] = 0 AND [Instructions] IS NOT NULL AND LEN([Instructions]) > 0))");
            table.CheckConstraint("CK_OrderDeliverySnapshots_Identity","[MethodId] > 0 AND [AddressId] > 0 AND LEN([MethodRevision]) = 12 AND LEN([AddressRevision]) = 12 AND LEN([MethodTitle]) BETWEEN 2 AND 100 AND LEN([ProvinceKey]) BETWEEN 1 AND 100 AND LEN([CityKey]) BETWEEN 1 AND 100 AND LEN([ApprovalDigest]) = 64 AND [ApprovalDigest] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-F0-9]%'");
            table.CheckConstraint("CK_OrderDeliverySnapshots_Dates","[QuoteIssuedUtc] <= [CreatedUtc] AND [CreatedUtc] < [QuoteExpiresUtc] AND DATEDIFF_BIG(millisecond,[QuoteIssuedUtc],[QuoteExpiresUtc]) <= 900000");
            table.ForeignKey(name:"FK_OrderDeliverySnapshots_Orders",column:x=>x.OrderId,principalSchema:"dbo",principalTable:"Orders",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey(name:"FK_OrderDeliverySnapshots_DeliveryMethods",column:x=>x.MethodId,principalSchema:"dbo",principalTable:"DeliveryMethods",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_OrderDeliverySnapshots_MethodId",schema:"dbo",table:"OrderDeliverySnapshots",column:"MethodId");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.OrderDeliverySnapshots) THROW 51000, 'Frozen payable evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropTable(name:"OrderDeliverySnapshots",schema:"dbo");
    }
}
