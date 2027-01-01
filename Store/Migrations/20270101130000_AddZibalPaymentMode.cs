using Microsoft.EntityFrameworkCore.Migrations;
namespace Store.Migrations;
public partial class AddZibalPaymentMode : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_ModeAmount","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_ModeAmount","PaymentAttempts","[Mode] IN (1, 2, 3) AND [AmountIrr] BETWEEN 1 AND 1000000000 AND ([Mode] <> 3 OR [AmountIrr] >= 1000)","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_Authority","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_Authority","PaymentAttempts","(([State] IN (1,2,3,9) AND [Authority] IS NULL) OR ([State] IN (4,5,6,7,8) AND [Authority] IS NOT NULL AND (([Mode] IN (1,2) AND LEN([Authority]) = 36 AND [Authority] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-zA-Z0-9]%' AND LEFT([Authority],1) = CASE [Mode] WHEN 1 THEN 'S' ELSE 'A' END) OR ([Mode] = 3 AND LEN([Authority]) BETWEEN 1 AND 19 AND [Authority] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND LEFT([Authority],1) <> '0' AND TRY_CONVERT(bigint,[Authority]) IS NOT NULL AND TRY_CONVERT(bigint,[Authority]) > 0))))","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_LiveBinding","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_LiveBinding","PaymentAttempts","[Mode] = 1 OR [MerchantVersion] IS NOT NULL","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_LiveRetry","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_LiveRetry","PaymentAttempts","(([Mode] = 1 AND [VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([Mode] IN (2,3) AND [VerificationClaims] BETWEEN 0 AND 3 AND (([VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([VerificationClaims] > 0 AND [NextVerifyUtc] IS NOT NULL AND [NextVerifyUtc] > [CreatedUtc]))))","dbo");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS(SELECT 1 FROM dbo.PaymentAttempts WHERE Mode=3) THROW 51000, 'Zibal payment evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_ModeAmount","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_ModeAmount","PaymentAttempts","[Mode] IN (1, 2) AND [AmountIrr] BETWEEN 1 AND 1000000000","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_Authority","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_Authority","PaymentAttempts","(([State] IN (1,2,3,9) AND [Authority] IS NULL) OR ([State] IN (4,5,6,7,8) AND [Authority] IS NOT NULL AND LEN([Authority]) = 36 AND [Authority] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-zA-Z0-9]%' AND LEFT([Authority],1) = CASE [Mode] WHEN 1 THEN 'S' ELSE 'A' END))","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_LiveBinding","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_LiveBinding","PaymentAttempts","[Mode] <> 2 OR [MerchantVersion] IS NOT NULL","dbo");
        migrationBuilder.DropCheckConstraint("CK_PaymentAttempts_LiveRetry","PaymentAttempts","dbo");
        migrationBuilder.AddCheckConstraint("CK_PaymentAttempts_LiveRetry","PaymentAttempts","(([Mode] = 1 AND [VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([Mode] = 2 AND [VerificationClaims] BETWEEN 0 AND 3 AND (([VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([VerificationClaims] > 0 AND [NextVerifyUtc] IS NOT NULL AND [NextVerifyUtc] > [CreatedUtc]))))","dbo");
    }
}
