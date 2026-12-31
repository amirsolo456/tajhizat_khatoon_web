using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddStoreSocialLinks:Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name:"InstagramUrl",schema:"dbo",table:"StoreBranding",type:"nvarchar(512)",maxLength:512,nullable:true);
        migrationBuilder.AddColumn<string>(name:"WhatsAppUrl",schema:"dbo",table:"StoreBranding",type:"nvarchar(512)",maxLength:512,nullable:true);
        migrationBuilder.AddColumn<string>(name:"YouTubeUrl",schema:"dbo",table:"StoreBranding",type:"nvarchar(512)",maxLength:512,nullable:true);
        migrationBuilder.AddColumn<string>(name:"RubikaUrl",schema:"dbo",table:"StoreBranding",type:"nvarchar(512)",maxLength:512,nullable:true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name:"InstagramUrl",schema:"dbo",table:"StoreBranding");
        migrationBuilder.DropColumn(name:"WhatsAppUrl",schema:"dbo",table:"StoreBranding");
        migrationBuilder.DropColumn(name:"YouTubeUrl",schema:"dbo",table:"StoreBranding");
        migrationBuilder.DropColumn(name:"RubikaUrl",schema:"dbo",table:"StoreBranding");
    }
}
