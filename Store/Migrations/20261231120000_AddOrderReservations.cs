using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddOrderReservations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"Orders",schema:"dbo",columns:table=>new
        {
            Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
            CustomerId=table.Column<long>(type:"bigint",nullable:false),
            CartId=table.Column<long>(type:"bigint",nullable:false),
            OperationId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            Number=table.Column<string>(type:"nvarchar(40)",maxLength:40,nullable:false),
            Status=table.Column<byte>(type:"tinyint",nullable:false),
            IsRehearsal=table.Column<bool>(type:"bit",nullable:false),
            SourceAddressId=table.Column<long>(type:"bigint",nullable:false),
            AddressTitle=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:false),
            RecipientName=table.Column<string>(type:"nvarchar(200)",maxLength:200,nullable:false),
            RecipientPhone=table.Column<string>(type:"nvarchar(13)",maxLength:13,nullable:false),
            Province=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            City=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            AddressLine=table.Column<string>(type:"nvarchar(500)",maxLength:500,nullable:false),
            Plaque=table.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:true),
            Unit=table.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:true),
            PostalCode=table.Column<string>(type:"varchar(10)",unicode:false,maxLength:10,nullable:false),
            RetailIrr=table.Column<long>(type:"bigint",nullable:false),
            TotalIrr=table.Column<long>(type:"bigint",nullable:false),
            DiscountIrr=table.Column<long>(type:"bigint",nullable:false),
            PremiumIrr=table.Column<long>(type:"bigint",nullable:false),
            CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ExpiresUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            PaymentReference=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:true),
            RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_Orders",x=>x.Id);
            table.CheckConstraint("CK_Orders_Status","[Status] IN (1, 2, 3, 4) AND (([Status] = 4 AND [PaymentReference] IS NOT NULL) OR ([Status] <> 4 AND [PaymentReference] IS NULL))");
            table.CheckConstraint("CK_Orders_Amounts","[RetailIrr] > 0 AND [TotalIrr] > 0 AND [DiscountIrr] >= 0 AND [PremiumIrr] >= 0 AND CONVERT(decimal(38,0),[RetailIrr])+[PremiumIrr]-[DiscountIrr]=[TotalIrr]");
            table.CheckConstraint("CK_Orders_Expiry","[ExpiresUtc] > [CreatedUtc]");
            table.CheckConstraint("CK_Orders_PostalCode","LEN([PostalCode]) = 10 AND [PostalCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'");
            table.ForeignKey("FK_Orders_Customers",x=>x.CustomerId,principalSchema:"dbo",principalTable:"Customers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey("FK_Orders_Carts",x=>x.CartId,principalSchema:"dbo",principalTable:"Carts",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_Orders_CartId",schema:"dbo",table:"Orders",column:"CartId");
        migrationBuilder.CreateIndex(name:"IX_Orders_CustomerId_OperationId",schema:"dbo",table:"Orders",columns:new[]{"CustomerId", "OperationId"},unique:true);
        migrationBuilder.CreateIndex(name:"IX_Orders_CustomerId_Id",schema:"dbo",table:"Orders",columns:new[]{"CustomerId", "Id"});
        migrationBuilder.CreateIndex(name:"IX_Orders_Number",schema:"dbo",table:"Orders",column:"Number",unique:true);
        migrationBuilder.CreateIndex(name:"IX_Orders_Status_ExpiresUtc",schema:"dbo",table:"Orders",columns:new[]{"Status", "ExpiresUtc"});
        migrationBuilder.CreateIndex(name:"IX_Orders_PaymentReference",schema:"dbo",table:"Orders",column:"PaymentReference",unique:true,filter:"[PaymentReference] IS NOT NULL");
        migrationBuilder.CreateTable(name:"OrderItems",schema:"dbo",columns:table=>new
        {
            OrderId=table.Column<long>(type:"bigint",nullable:false),
            ProductVariantId=table.Column<long>(type:"bigint",nullable:false),
            ProductName=table.Column<string>(type:"nvarchar(300)",maxLength:300,nullable:false),
            ProductSlug=table.Column<string>(type:"nvarchar(200)",maxLength:200,nullable:false),
            Sku=table.Column<string>(type:"nvarchar(200)",maxLength:200,nullable:false),
            VariantLabel=table.Column<string>(type:"nvarchar(max)",nullable:false),
            Quantity=table.Column<int>(type:"int",nullable:false),
            RetailUnitIrr=table.Column<long>(type:"bigint",nullable:false),
            UnitIrr=table.Column<long>(type:"bigint",nullable:false),
            TotalIrr=table.Column<long>(type:"bigint",nullable:false),
            DiscountIrr=table.Column<long>(type:"bigint",nullable:false),
            PremiumIrr=table.Column<long>(type:"bigint",nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_OrderItems",x=>new {x.OrderId,x.ProductVariantId});
            table.CheckConstraint("CK_OrderItems_Amounts","[Quantity] > 0 AND [RetailUnitIrr] > 0 AND [UnitIrr] > 0 AND [TotalIrr] > 0 AND [DiscountIrr] >= 0 AND [PremiumIrr] >= 0 AND CONVERT(decimal(38,0),[UnitIrr])*[Quantity]=[TotalIrr] AND CONVERT(decimal(38,0),[RetailUnitIrr])*[Quantity]+[PremiumIrr]-[DiscountIrr]=[TotalIrr]");
            table.ForeignKey("FK_OrderItems_Orders",x=>x.OrderId,principalSchema:"dbo",principalTable:"Orders",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey("FK_OrderItems_ProductVariants",x=>x.ProductVariantId,principalSchema:"dbo",principalTable:"ProductVariants",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_OrderItems_ProductVariantId",schema:"dbo",table:"OrderItems",column:"ProductVariantId");
        migrationBuilder.CreateTable(name:"OrderReservations",schema:"dbo",columns:table=>new
        {
            OrderId=table.Column<long>(type:"bigint",nullable:false),
            ProductVariantId=table.Column<long>(type:"bigint",nullable:false),
            WarehouseId=table.Column<long>(type:"bigint",nullable:false),
            Quantity=table.Column<int>(type:"int",nullable:false),
            Status=table.Column<byte>(type:"tinyint",nullable:false),
            CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            CompletedUtc=table.Column<DateTime>(type:"datetime2",nullable:true)
        },constraints:table=>
        {
            table.PrimaryKey("PK_OrderReservations",x=>new {x.OrderId,x.ProductVariantId,x.WarehouseId});
            table.CheckConstraint("CK_OrderReservations_Quantity","[Quantity] > 0");
            table.CheckConstraint("CK_OrderReservations_Status","([Status] = 1 AND [CompletedUtc] IS NULL) OR ([Status] IN (2, 3) AND [CompletedUtc] IS NOT NULL)");
            table.ForeignKey("FK_OrderReservations_OrderItems",x=>new {x.OrderId,x.ProductVariantId},principalSchema:"dbo",principalTable:"OrderItems",principalColumns:new[]{"OrderId", "ProductVariantId"},onDelete:ReferentialAction.NoAction);
            table.ForeignKey("FK_OrderReservations_InventoryBalances",x=>new {x.ProductVariantId,x.WarehouseId},principalSchema:"dbo",principalTable:"InventoryBalances",principalColumns:new[]{"ProductVariantId", "WarehouseId"},onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_OrderReservations_ProductVariantId_WarehouseId",schema:"dbo",table:"OrderReservations",columns:new[]{"ProductVariantId", "WarehouseId"});
        migrationBuilder.CreateTable(name:"OrderSettings",schema:"dbo",columns:table=>new
        {
            Id=table.Column<int>(type:"int",nullable:false),
            ReservationMinutes=table.Column<int>(type:"int",nullable:false),
            ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ModifiedBy=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_OrderSettings",x=>x.Id);
            table.CheckConstraint("CK_OrderSettings_Singleton","[Id] = 1 AND [ReservationMinutes] >= 1 AND [ReservationMinutes] <= 1440");
        });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name:"OrderSettings",schema:"dbo");
        migrationBuilder.DropTable(name:"OrderReservations",schema:"dbo");
        migrationBuilder.DropTable(name:"OrderItems",schema:"dbo");
        migrationBuilder.DropTable(name:"Orders",schema:"dbo");
    }
}
