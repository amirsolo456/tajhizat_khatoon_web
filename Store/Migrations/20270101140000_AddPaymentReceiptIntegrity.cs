using Microsoft.EntityFrameworkCore.Migrations;
namespace Store.Migrations;
public partial class AddPaymentReceiptIntegrity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("RequestIntegrityMac","PaymentAttempts","varchar(64)",unicode:false,maxLength:64,schema:"dbo",nullable:true);
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_RequestMac","PaymentAttempts","[RequestIntegrityMac] IS NULL OR ([Mode] IN (2,3) AND [Authority] IS NOT NULL AND LEN([RequestIntegrityMac]) = 64 AND [RequestIntegrityMac] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-F0-9]%')","dbo");
        migrationBuilder.AddColumn<string>("ReceiptIntegrityMac","PaymentAttempts","varchar(64)",unicode:false,maxLength:64,schema:"dbo",nullable:true);
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_IntegrityMac","PaymentAttempts",
            "[ReceiptIntegrityMac] IS NULL OR ([Mode] IN (2,3) AND [State] = 8 AND LEN([ReceiptIntegrityMac]) = 64 AND [ReceiptIntegrityMac] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-F0-9]%')","dbo");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS(SELECT 1 FROM dbo.PaymentAttempts WHERE ReceiptIntegrityMac IS NOT NULL OR RequestIntegrityMac IS NOT NULL) THROW 51000, 'Authenticated receipt evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_IntegrityMac","PaymentAttempts","dbo");
        migrationBuilder.DropColumn("ReceiptIntegrityMac","PaymentAttempts","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_RequestMac","PaymentAttempts","dbo");
        migrationBuilder.DropColumn("RequestIntegrityMac","PaymentAttempts","dbo");
    }
}
