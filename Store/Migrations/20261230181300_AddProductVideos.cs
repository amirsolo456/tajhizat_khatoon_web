using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations
{
    // Additive migration: the original catalog tables and their data remain unchanged.
    public partial class AddProductVideos : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name:"ProductVideos", schema:"dbo",
                columns:table=>new
                {
                    Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
                    ProductId=table.Column<long>(type:"bigint",nullable:false),
                    FileReference=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:false),
                    PosterReference=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:false),
                    Title=table.Column<string>(type:"nvarchar(300)",maxLength:300,nullable:false),
                    DisplayOrder=table.Column<int>(type:"int",nullable:false),
                    DurationSeconds=table.Column<int>(type:"int",nullable:false),
                    PixelWidth=table.Column<int>(type:"int",nullable:false),
                    PixelHeight=table.Column<int>(type:"int",nullable:false),
                    SizeBytes=table.Column<long>(type:"bigint",nullable:false),
                    CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                    ModifiedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                    IsActive=table.Column<bool>(type:"bit",nullable:false),
                    IsArchived=table.Column<bool>(type:"bit",nullable:false)
                },
                constraints:table=>
                {
                    table.PrimaryKey("PK_ProductVideos",x=>x.Id);
                    table.ForeignKey(name:"FK_ProductVideos_Products",column:x=>x.ProductId,principalSchema:"dbo",principalTable:"Products",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
                });
            migrationBuilder.CreateIndex("IX_ProductVideos_FileReference","ProductVideos","FileReference",schema:"dbo",unique:true);
            migrationBuilder.CreateIndex("IX_ProductVideos_ProductId_DisplayOrder","ProductVideos",new[]{"ProductId","DisplayOrder"},schema:"dbo");
        }
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name:"ProductVideos",schema:"dbo");
        }
    }
}
