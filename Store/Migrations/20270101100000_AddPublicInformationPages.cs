using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddPublicInformationPages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PublicInformationPages",
            schema: "dbo",
            columns: table => new
            {
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                Summary = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                Body = table.Column<string>(type: "nvarchar(max)", maxLength: 12000, nullable: false),
                IsPublished = table.Column<bool>(type: "bit", nullable: false),
                PublishedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ModifiedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ModifiedByAdminId = table.Column<long>(type: "bigint", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PublicInformationPages", x => x.Kind);
                table.CheckConstraint("CK_PublicInformationPages_Kind", "[Kind] BETWEEN 1 AND 7");
                table.CheckConstraint("CK_PublicInformationPages_Publication", "(([IsPublished] = 0 AND [PublishedUtc] IS NULL) OR ([IsPublished] = 1 AND [PublishedUtc] IS NOT NULL))");
                table.CheckConstraint("CK_PublicInformationPages_PublishedContent", "[IsPublished] = 0 OR (LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Body]))) > 0)");
                table.CheckConstraint("CK_PublicInformationPages_BodyLength", "DATALENGTH([Body]) <= 24000");
                table.ForeignKey("FK_PublicInformationPages_AdminUsers", x => x.ModifiedByAdminId, "AdminUsers", principalColumn: "Id", principalSchema: "dbo", onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.CreateIndex(name: "IX_PublicInformationPages_ModifiedByAdminId", schema: "dbo", table: "PublicInformationPages", column: "ModifiedByAdminId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never silently erase business policy text, drafts or publishing decisions.
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.PublicInformationPages) THROW 51000, 'Public information pages exist; downgrade requires reviewed data preservation.', 1;");
        migrationBuilder.DropTable(name: "PublicInformationPages", schema: "dbo");
    }
}
