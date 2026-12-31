using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddPaymentAttempts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name:"PaymentAttempts", schema:"dbo",
            columns:table=>new
            {
                Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                OrderId=table.Column<long>(type:"bigint",nullable:false),
                Mode=table.Column<byte>(type:"tinyint",nullable:false),
                AmountIrr=table.Column<long>(type:"bigint",nullable:false),
                State=table.Column<byte>(type:"tinyint",nullable:false),
                Authority=table.Column<string>(type:"varchar(36)",unicode:false,maxLength:36,nullable:true,collation:"Latin1_General_100_BIN2"),
                Reference=table.Column<long>(type:"bigint",nullable:true),
                CreatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                UpdatedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
                EvidenceUtc=table.Column<DateTime>(type:"datetime2",nullable:true),
                LeaseToken=table.Column<Guid>(type:"uniqueidentifier",nullable:true),
                LeaseUntilUtc=table.Column<DateTime>(type:"datetime2",nullable:true),
                RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
            },
            constraints:table=>
            {
                table.PrimaryKey("PK_PaymentAttempts",x=>x.Id);
                table.ForeignKey("FK_PaymentAttempts_Orders",x=>x.OrderId,"Orders","Id",principalSchema:"dbo",onDelete:ReferentialAction.NoAction);
                table.CheckConstraint("CK_PaymentAttempts_ModeAmount", "[Mode] IN (1, 2) AND [AmountIrr] BETWEEN 1 AND 1000000000");
                table.CheckConstraint("CK_PaymentAttempts_State", "[State] IN (1, 2, 3, 4, 5, 6, 7, 8, 9)");
                table.CheckConstraint("CK_PaymentAttempts_Authority", "(([State] IN (1,2,3,9) AND [Authority] IS NULL) OR ([State] IN (4,5,6,7,8) AND [Authority] IS NOT NULL AND LEN([Authority]) = 36 AND [Authority] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-zA-Z0-9]%' AND LEFT([Authority],1) = CASE [Mode] WHEN 1 THEN 'S' ELSE 'A' END))");
                table.CheckConstraint("CK_PaymentAttempts_Lease", "(([State] IN (2,5) AND [LeaseToken] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL AND [LeaseUntilUtc] > [UpdatedUtc]) OR ([State] NOT IN (2,5) AND [LeaseToken] IS NULL AND [LeaseUntilUtc] IS NULL))");
                table.CheckConstraint("CK_PaymentAttempts_Receipt", "(([State] = 8 AND [Reference] IS NOT NULL AND [Reference] > 0 AND [EvidenceUtc] IS NOT NULL AND [EvidenceUtc] = [UpdatedUtc]) OR ([State] = 7 AND ([Reference] IS NULL OR [Reference] > 0) AND [EvidenceUtc] IS NOT NULL AND [EvidenceUtc] = [UpdatedUtc]) OR ([State] NOT IN (7,8) AND [Reference] IS NULL AND [EvidenceUtc] IS NULL))");
                table.CheckConstraint("CK_PaymentAttempts_Dates", "[UpdatedUtc] >= [CreatedUtc]");
            });
        migrationBuilder.CreateIndex(name:"IX_PaymentAttempts_OrderId",schema:"dbo",table:"PaymentAttempts",column:"OrderId",unique:true);
        migrationBuilder.CreateIndex(name:"IX_PaymentAttempts_Mode_Authority",schema:"dbo",table:"PaymentAttempts",columns:new[]{"Mode","Authority"},unique:true,filter:"[Authority] IS NOT NULL");
        migrationBuilder.CreateIndex(name:"IX_PaymentAttempts_Mode_Reference",schema:"dbo",table:"PaymentAttempts",columns:new[]{"Mode","Reference"},unique:true,filter:"[Reference] IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never silently erase payment evidence; this migration is additive only.
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [dbo].[PaymentAttempts]) THROW 51000, 'Payment evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropTable(name:"PaymentAttempts",schema:"dbo");
    }
}
