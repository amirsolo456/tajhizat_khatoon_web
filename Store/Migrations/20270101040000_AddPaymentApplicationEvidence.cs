using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddPaymentApplicationEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(name:"MerchantVersion",schema:"dbo",table:"PaymentAttempts",type:"uniqueidentifier",nullable:true);
        migrationBuilder.AddColumn<byte>(name:"ApplicationOutcome",schema:"dbo",table:"PaymentAttempts",type:"tinyint",nullable:true);
        migrationBuilder.AddColumn<byte>(name:"ReviewReason",schema:"dbo",table:"PaymentAttempts",type:"tinyint",nullable:true);
        migrationBuilder.AddColumn<DateTime>(name:"ApplicationUtc",schema:"dbo",table:"PaymentAttempts",type:"datetime2",nullable:true);
        migrationBuilder.AddCheckConstraint(name:"CK_PaymentAttempts_MerchantVersion",schema:"dbo",table:"PaymentAttempts",sql:"[MerchantVersion] IS NULL OR [MerchantVersion] <> '00000000-0000-0000-0000-000000000000'");
        migrationBuilder.AddCheckConstraint(name:"CK_PaymentAttempts_Application",schema:"dbo",table:"PaymentAttempts",sql:"(([ApplicationOutcome] IS NULL AND [ApplicationUtc] IS NULL AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 1 AND [State] = 8 AND [Reference] IS NOT NULL AND [MerchantVersion] IS NOT NULL AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 2 AND [State] NOT IN (2,5) AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NOT NULL AND [ReviewReason] IN (1,2,3,4,5,6,7,8,9,10)))");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [dbo].[PaymentAttempts] WHERE [MerchantVersion] IS NOT NULL OR [ApplicationOutcome] IS NOT NULL) THROW 51000, 'Payment application evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropCheckConstraint(name:"CK_PaymentAttempts_MerchantVersion",schema:"dbo",table:"PaymentAttempts");
        migrationBuilder.DropCheckConstraint(name:"CK_PaymentAttempts_Application",schema:"dbo",table:"PaymentAttempts");
        foreach(var name in new[]{"MerchantVersion","ApplicationOutcome","ReviewReason","ApplicationUtc"})
            migrationBuilder.DropColumn(name:name,schema:"dbo",table:"PaymentAttempts");
    }
}
