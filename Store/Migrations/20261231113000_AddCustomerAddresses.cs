using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddCustomerAddresses : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"CustomerAddresses",schema:"dbo",columns:table=>new
        {
            Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
            CustomerId=table.Column<long>(type:"bigint",nullable:false),
            Title=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:false),
            RecipientName=table.Column<string>(type:"nvarchar(200)",maxLength:200,nullable:false),
            RecipientPhone=table.Column<string>(type:"nvarchar(13)",maxLength:13,nullable:false),
            Province=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            City=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:false),
            AddressLine=table.Column<string>(type:"nvarchar(500)",maxLength:500,nullable:false),
            Plaque=table.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:true),
            Unit=table.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:true),
            PostalCode=table.Column<string>(type:"varchar(10)",unicode:false,maxLength:10,nullable:false),
            IsDefault=table.Column<bool>(type:"bit",nullable:false),
            CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_CustomerAddresses",x=>x.Id);
            table.CheckConstraint("CK_CustomerAddresses_PostalCode","LEN([PostalCode]) = 10 AND [PostalCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'");
            table.ForeignKey("FK_CustomerAddresses_Customers",x=>x.CustomerId,principalSchema:"dbo",principalTable:"Customers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_CustomerAddresses_CustomerId",schema:"dbo",table:"CustomerAddresses",column:"CustomerId",unique:true,filter:"[IsDefault] = 1");
        migrationBuilder.CreateIndex(name:"IX_CustomerAddresses_CustomerId_Id",schema:"dbo",table:"CustomerAddresses",columns:new[]{"CustomerId","Id"});
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name:"CustomerAddresses",schema:"dbo");
    }
}
