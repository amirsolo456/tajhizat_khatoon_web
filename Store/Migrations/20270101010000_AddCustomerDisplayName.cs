using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddCustomerDisplayName : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name:"DisplayName",schema:"dbo",table:"Customers",type:"nvarchar(80)",maxLength:80,nullable:true);
        migrationBuilder.AddColumn<DateTime>(name:"DisplayNameConsentUtc",schema:"dbo",table:"Customers",type:"datetime2",nullable:true);
        migrationBuilder.AddColumn<DateTime>(name:"DisplayNameDecisionUtc",schema:"dbo",table:"Customers",type:"datetime2",nullable:true);
        migrationBuilder.AddCheckConstraint(name:"CK_Customers_DisplayNameDecision",schema:"dbo",table:"Customers",sql:"(([DisplayNameDecisionUtc] IS NULL AND [DisplayName] IS NULL AND [DisplayNameConsentUtc] IS NULL) OR ([DisplayNameDecisionUtc] IS NOT NULL AND (([DisplayName] IS NULL AND [DisplayNameConsentUtc] IS NULL) OR ([DisplayName] IS NOT NULL AND LEN([DisplayName]) BETWEEN 2 AND 80 AND [DisplayName] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[0-9۰-۹٠-٩]%' AND ([DisplayNameConsentUtc] IS NULL OR [DisplayNameConsentUtc] <= [DisplayNameDecisionUtc])))))");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Do not silently erase a customer's consent, refusal or chosen label.
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.Customers WHERE DisplayNameDecisionUtc IS NOT NULL) THROW 51000, 'Customer display decisions exist; downgrade requires reviewed data preservation.', 1;");
        migrationBuilder.DropCheckConstraint(name:"CK_Customers_DisplayNameDecision",schema:"dbo",table:"Customers");
        migrationBuilder.DropColumn(name:"DisplayName",schema:"dbo",table:"Customers");
        migrationBuilder.DropColumn(name:"DisplayNameConsentUtc",schema:"dbo",table:"Customers");
        migrationBuilder.DropColumn(name:"DisplayNameDecisionUtc",schema:"dbo",table:"Customers");
    }
}
