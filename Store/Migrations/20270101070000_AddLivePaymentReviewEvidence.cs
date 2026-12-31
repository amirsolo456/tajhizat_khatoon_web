using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddLivePaymentReviewEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name:"VerificationClaims",schema:"dbo",table:"PaymentAttempts",type:"int",nullable:false,defaultValue:0);
        migrationBuilder.AddColumn<DateTime>(name:"NextVerifyUtc",schema:"dbo",table:"PaymentAttempts",type:"datetime2",nullable:true);
        migrationBuilder.DropCheckConstraint(name:"CK_PaymentAttempts_Application",schema:"dbo",table:"PaymentAttempts");
        migrationBuilder.AddCheckConstraint(name:"CK_PaymentAttempts_Application",schema:"dbo",table:"PaymentAttempts",sql:"(([ApplicationOutcome] IS NULL AND [ApplicationUtc] IS NULL AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 1 AND [State] = 8 AND [Reference] IS NOT NULL AND [MerchantVersion] IS NOT NULL AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 2 AND [State] NOT IN (2,5) AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NOT NULL AND [ReviewReason] IN (1,2,3,4,5,6,7,8,9,10,11,12)))");
        migrationBuilder.DropCheckConstraint(name:"CK_OrderStatusHistory_Status",schema:"dbo",table:"OrderStatusHistory");
        migrationBuilder.AddCheckConstraint(name:"CK_OrderStatusHistory_Status",schema:"dbo",table:"OrderStatusHistory",sql:"[ToStatus] IN (1, 2, 3, 4) AND (([FromStatus] IS NULL AND (([Actor] = 1 AND [ToStatus] = 1) OR [Actor] = 5)) OR ([FromStatus] IS NOT NULL AND [FromStatus] = 1 AND (([ToStatus] = 2 AND [Actor] IN (1, 2)) OR ([ToStatus] = 3 AND [Actor] = 3) OR ([ToStatus] = 4 AND [Actor] IN (4, 6)))))");
        migrationBuilder.DropCheckConstraint(name:"CK_OrderStatusHistory_Actor",schema:"dbo",table:"OrderStatusHistory");
        migrationBuilder.AddCheckConstraint(name:"CK_OrderStatusHistory_Actor",schema:"dbo",table:"OrderStatusHistory",sql:"[Actor] IN (1, 2, 3, 4, 5, 6) AND (([Actor] IN (1, 2) AND [ActorId] IS NOT NULL AND LEN([ActorId]) > 0) OR ([Actor] IN (3, 4, 5, 6) AND [ActorId] IS NULL)) AND ([Actor] <> 2 OR ([ActorLabel] IS NOT NULL AND LEN([ActorLabel]) > 0 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0))");
        migrationBuilder.AddCheckConstraint(name:"CK_PaymentAttempts_LiveBinding",schema:"dbo",table:"PaymentAttempts",sql:"[Mode] <> 2 OR [MerchantVersion] IS NOT NULL");
        migrationBuilder.AddCheckConstraint(name:"CK_PaymentAttempts_LiveRetry",schema:"dbo",table:"PaymentAttempts",sql:"(([Mode] = 1 AND [VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([Mode] = 2 AND [VerificationClaims] BETWEEN 0 AND 3 AND (([VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([VerificationClaims] > 0 AND [NextVerifyUtc] IS NOT NULL AND [NextVerifyUtc] > [CreatedUtc]))))");
        migrationBuilder.CreateTable(name:"PaymentReviewEvents",schema:"dbo",columns: table => new
        {
            Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            Action=table.Column<byte>(type:"tinyint",nullable:false),
            AdministratorId=table.Column<long>(type:"bigint",nullable:false),
            PaymentAttemptId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            RecordedUtc=table.Column<DateTime>(type:"datetime2",nullable:false)
        },constraints: table=>
        {
            table.PrimaryKey("PK_PaymentReviewEvents",x=>x.Id);
            table.CheckConstraint("CK_PaymentReviewEvents_Action","[AdministratorId] > 0 AND [Action] IN (1, 2, 3)");
            table.ForeignKey(name:"FK_PaymentReviewEvents_PaymentAttempts",column:x=>x.PaymentAttemptId,principalSchema:"dbo",principalTable:"PaymentAttempts",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey(name:"FK_PaymentReviewEvents_AdminUsers",column:x=>x.AdministratorId,principalSchema:"dbo",principalTable:"AdminUsers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_PaymentReviewEvents_AdministratorId",schema:"dbo",table:"PaymentReviewEvents",column:"AdministratorId");
        migrationBuilder.CreateIndex(name:"IX_PaymentReviewEvents_PaymentAttemptId_RecordedUtc",schema:"dbo",table:"PaymentReviewEvents",columns:new[]{"PaymentAttemptId","RecordedUtc"});
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.PaymentReviewEvents) OR EXISTS (SELECT 1 FROM dbo.PaymentAttempts WHERE [Mode]=2 OR [VerificationClaims]<>0 OR [NextVerifyUtc] IS NOT NULL) OR EXISTS (SELECT 1 FROM dbo.OrderStatusHistory WHERE [Actor]=6) THROW 51000, 'Live payment evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropTable(name:"PaymentReviewEvents",schema:"dbo");
        migrationBuilder.DropCheckConstraint(name:"CK_PaymentAttempts_LiveBinding",schema:"dbo",table:"PaymentAttempts");
        migrationBuilder.DropCheckConstraint(name:"CK_PaymentAttempts_LiveRetry",schema:"dbo",table:"PaymentAttempts");
        migrationBuilder.DropCheckConstraint(name:"CK_PaymentAttempts_Application",schema:"dbo",table:"PaymentAttempts");
        migrationBuilder.AddCheckConstraint(name:"CK_PaymentAttempts_Application",schema:"dbo",table:"PaymentAttempts",sql:"(([ApplicationOutcome] IS NULL AND [ApplicationUtc] IS NULL AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 1 AND [State] = 8 AND [Reference] IS NOT NULL AND [MerchantVersion] IS NOT NULL AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 2 AND [State] NOT IN (2,5) AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NOT NULL AND [ReviewReason] IN (1,2,3,4,5,6,7,8,9,10)))");
        migrationBuilder.DropCheckConstraint(name:"CK_OrderStatusHistory_Status",schema:"dbo",table:"OrderStatusHistory");
        migrationBuilder.AddCheckConstraint(name:"CK_OrderStatusHistory_Status",schema:"dbo",table:"OrderStatusHistory",sql:"[ToStatus] IN (1, 2, 3, 4) AND (([FromStatus] IS NULL AND (([Actor] = 1 AND [ToStatus] = 1) OR [Actor] = 5)) OR ([FromStatus] IS NOT NULL AND [FromStatus] = 1 AND (([ToStatus] = 2 AND [Actor] IN (1, 2)) OR ([ToStatus] = 3 AND [Actor] = 3) OR ([ToStatus] = 4 AND [Actor] = 4))))");
        migrationBuilder.DropCheckConstraint(name:"CK_OrderStatusHistory_Actor",schema:"dbo",table:"OrderStatusHistory");
        migrationBuilder.AddCheckConstraint(name:"CK_OrderStatusHistory_Actor",schema:"dbo",table:"OrderStatusHistory",sql:"[Actor] IN (1, 2, 3, 4, 5) AND (([Actor] IN (1, 2) AND [ActorId] IS NOT NULL AND LEN([ActorId]) > 0) OR ([Actor] IN (3, 4, 5) AND [ActorId] IS NULL)) AND ([Actor] <> 2 OR ([ActorLabel] IS NOT NULL AND LEN([ActorLabel]) > 0 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0))");
        migrationBuilder.DropColumn(name:"VerificationClaims",schema:"dbo",table:"PaymentAttempts");
        migrationBuilder.DropColumn(name:"NextVerifyUtc",schema:"dbo",table:"PaymentAttempts");
    }
}
