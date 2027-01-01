using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddPaymentInquiryEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"PaymentInquiryEvidence",schema:"dbo",columns: table => new
        {
            Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            PaymentAttemptId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            MerchantVersion=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            AdministratorId=table.Column<long>(type:"bigint",nullable:false),
            State=table.Column<byte>(type:"tinyint",nullable:false),
            RequestedUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            DeadlineUtc=table.Column<DateTime>(type:"datetime2",nullable:false),
            CompletedUtc=table.Column<DateTime>(type:"datetime2",nullable:true),
            Status=table.Column<byte>(type:"tinyint",nullable:true),
            RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:false)
        },constraints: table=>
        {
            table.PrimaryKey("PK_PaymentInquiryEvidence",x=>x.Id);
            table.UniqueConstraint("AK_PaymentInquiryEvidence_Id_PaymentAttemptId",x=>new{x.Id,x.PaymentAttemptId});
            table.CheckConstraint("CK_PaymentInquiryEvidence_State","(([State] = 1 AND [CompletedUtc] IS NULL AND [Status] IS NULL) OR ([State] = 2 AND [CompletedUtc] IS NOT NULL AND [CompletedUtc] < [DeadlineUtc] AND [Status] IS NOT NULL AND [Status] BETWEEN 1 AND 5) OR ([State] = 3 AND [CompletedUtc] IS NOT NULL AND [Status] IS NULL))");
            table.CheckConstraint("CK_PaymentInquiryEvidence_Dates","[DeadlineUtc] > [RequestedUtc] AND DATEDIFF_BIG(millisecond,[RequestedUtc],[DeadlineUtc]) <= 120000 AND ([CompletedUtc] IS NULL OR [CompletedUtc] >= [RequestedUtc])");
            table.CheckConstraint("CK_PaymentInquiryEvidence_Identity","[AdministratorId] > 0 AND [MerchantVersion] <> '00000000-0000-0000-0000-000000000000'");
            table.ForeignKey(name:"FK_PaymentInquiryEvidence_PaymentAttempts",column:x=>x.PaymentAttemptId,principalSchema:"dbo",principalTable:"PaymentAttempts",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey(name:"FK_PaymentInquiryEvidence_AdminUsers",column:x=>x.AdministratorId,principalSchema:"dbo",principalTable:"AdminUsers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_PaymentInquiryEvidence_AdministratorId",schema:"dbo",table:"PaymentInquiryEvidence",column:"AdministratorId");
        migrationBuilder.CreateIndex(name:"IX_PaymentInquiryEvidence_PaymentAttemptId",schema:"dbo",table:"PaymentInquiryEvidence",column:"PaymentAttemptId",unique:true,filter:"[State] = 1");
        migrationBuilder.CreateIndex(name:"IX_PaymentInquiryEvidence_PaymentAttemptId_RequestedUtc",schema:"dbo",table:"PaymentInquiryEvidence",columns:new[]{"PaymentAttemptId","RequestedUtc"});
        migrationBuilder.CreateTable(name:"PaymentReviewResolutions",schema:"dbo",columns: table => new
        {
            Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            PaymentAttemptId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            InquiryId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            AdministratorId=table.Column<long>(type:"bigint",nullable:false),
            PayableIrr=table.Column<long>(type:"bigint",nullable:false),
            RecordedUtc=table.Column<DateTime>(type:"datetime2",nullable:false)
        },constraints: table=>
        {
            table.PrimaryKey("PK_PaymentReviewResolutions",x=>x.Id);
            table.CheckConstraint("CK_PaymentReviewResolutions_Amount","[AdministratorId] > 0 AND [PayableIrr] BETWEEN 1 AND 1000000000");
            table.ForeignKey(name:"FK_PaymentReviewResolutions_Inquiry",columns:x=>new{x.InquiryId,x.PaymentAttemptId},principalSchema:"dbo",principalTable:"PaymentInquiryEvidence",principalColumns:new[]{"Id","PaymentAttemptId"},onDelete:ReferentialAction.NoAction);
            table.ForeignKey(name:"FK_PaymentReviewResolutions_AdminUsers",column:x=>x.AdministratorId,principalSchema:"dbo",principalTable:"AdminUsers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_PaymentReviewResolutions_AdministratorId",schema:"dbo",table:"PaymentReviewResolutions",column:"AdministratorId");
        migrationBuilder.CreateIndex(name:"IX_PaymentReviewResolutions_PaymentAttemptId",schema:"dbo",table:"PaymentReviewResolutions",column:"PaymentAttemptId",unique:true);
        migrationBuilder.CreateIndex(name:"IX_PaymentReviewResolutions_InquiryId_PaymentAttemptId",schema:"dbo",table:"PaymentReviewResolutions",columns:new[]{"InquiryId","PaymentAttemptId"});
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.PaymentInquiryEvidence) OR EXISTS (SELECT 1 FROM dbo.PaymentReviewResolutions) THROW 51000, 'Payment inquiry or release evidence exists; downgrade forbidden.', 1;");
        migrationBuilder.DropTable(name:"PaymentReviewResolutions",schema:"dbo");
        migrationBuilder.DropTable(name:"PaymentInquiryEvidence",schema:"dbo");
    }
}
