using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations
{
    public partial class AddCustomerPhoneAuth : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(name:"Customers",schema:"dbo",columns:table=>new{
                Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
                Phone=table.Column<string>(type:"nvarchar(13)",maxLength:13,nullable:false),
                Name=table.Column<string>(type:"nvarchar(200)",maxLength:200,nullable:true),
                CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                IsActive=table.Column<bool>(type:"bit",nullable:false)
            },constraints:table=>table.PrimaryKey("PK_Customers",x=>x.Id));
            migrationBuilder.CreateIndex("IX_Customers_Phone","Customers","Phone",schema:"dbo",unique:true);
            migrationBuilder.CreateTable(name:"CustomerOtps",schema:"dbo",columns:table=>new{
                Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
                Phone=table.Column<string>(type:"nvarchar(13)",maxLength:13,nullable:false),
                ChallengeId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                CodeHash=table.Column<string>(type:"varchar(64)",unicode:false,maxLength:64,nullable:true),
                ExpiresUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                LastSentUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                WindowStartUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                SendCount=table.Column<int>(type:"int",nullable:false),
                FailedAttempts=table.Column<int>(type:"int",nullable:false)
            },constraints:table=>table.PrimaryKey("PK_CustomerOtps",x=>x.Id));
            migrationBuilder.CreateIndex("IX_CustomerOtps_Phone","CustomerOtps","Phone",schema:"dbo",unique:true);
        }
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name:"CustomerOtps",schema:"dbo");
            migrationBuilder.DropTable(name:"Customers",schema:"dbo");
        }
    }
}
