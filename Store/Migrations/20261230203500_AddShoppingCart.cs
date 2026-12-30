using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddShoppingCart : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"Carts",schema:"dbo",columns:table=>new
        {
            Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
            CustomerId=table.Column<long>(type:"bigint",nullable:true),
            GuestTokenHash=table.Column<string>(type:"varchar(64)",unicode:false,maxLength:64,nullable:true),
            Status=table.Column<byte>(type:"tinyint",nullable:false),
            CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ExpiresUtc=table.Column<DateTime>(type:"datetime2",nullable:true),
            RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_Carts",x=>x.Id);
            table.CheckConstraint("CK_Carts_Owner","([CustomerId] IS NOT NULL AND [GuestTokenHash] IS NULL AND [ExpiresUtc] IS NULL) OR ([CustomerId] IS NULL AND [GuestTokenHash] IS NOT NULL AND [ExpiresUtc] IS NOT NULL)");
            table.CheckConstraint("CK_Carts_Status","[Status] IN (1, 2, 3)");
            table.ForeignKey("FK_Carts_Customers",x=>x.CustomerId,principalSchema:"dbo",principalTable:"Customers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateTable(name:"CartItems",schema:"dbo",columns:table=>new
        {
            CartId=table.Column<long>(type:"bigint",nullable:false),
            ProductVariantId=table.Column<long>(type:"bigint",nullable:false),
            Quantity=table.Column<int>(type:"int",nullable:false),
            CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_CartItems",x=>new{x.CartId,x.ProductVariantId});
            table.CheckConstraint("CK_CartItems_Quantity","[Quantity] > 0");
            table.ForeignKey("FK_CartItems_Carts",x=>x.CartId,principalSchema:"dbo",principalTable:"Carts",principalColumn:"Id",onDelete:ReferentialAction.Cascade);
            table.ForeignKey("FK_CartItems_ProductVariants",x=>x.ProductVariantId,principalSchema:"dbo",principalTable:"ProductVariants",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_Carts_CustomerId",schema:"dbo",table:"Carts",column:"CustomerId",unique:true,filter:"[CustomerId] IS NOT NULL AND [Status] = 1");
        migrationBuilder.CreateIndex(name:"IX_Carts_GuestTokenHash",schema:"dbo",table:"Carts",column:"GuestTokenHash",unique:true,filter:"[GuestTokenHash] IS NOT NULL AND [Status] = 1");
        migrationBuilder.CreateIndex(name:"IX_CartItems_ProductVariantId",schema:"dbo",table:"CartItems",column:"ProductVariantId");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name:"CartItems",schema:"dbo");
        migrationBuilder.DropTable(name:"Carts",schema:"dbo");
    }
}
