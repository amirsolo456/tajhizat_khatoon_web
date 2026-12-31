using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddStoreBranding : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"StoreBranding",schema:"dbo",columns:table=>new
        {
            Id=table.Column<int>(type:"int",nullable:false),
            LogoReference=table.Column<string>(type:"nvarchar(128)",maxLength:128,nullable:false),
            ModifiedBy=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:true),
            ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_StoreBranding",x=>x.Id);
            table.CheckConstraint("CK_StoreBranding_Singleton","[Id] = 1 AND LEN([LogoReference]) > 0");
        });
        // The owner-supplied bundled default is a database-relative reference.
        migrationBuilder.Sql("INSERT INTO dbo.StoreBranding (Id,LogoReference,ModifiedBy,ModifiedUtc) VALUES (1,N'/images/branding/khatoon-logo.webp',NULL,SYSUTCDATETIME());");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name:"StoreBranding",schema:"dbo");
    }
}
