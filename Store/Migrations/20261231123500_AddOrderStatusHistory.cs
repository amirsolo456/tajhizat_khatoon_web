using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Migrations;

public partial class AddOrderStatusHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"OrderStatusHistory",schema:"dbo",columns:table=>new
        {
            Id=table.Column<long>(type:"bigint",nullable:false).Annotation("SqlServer:Identity","1, 1"),
            OrderId=table.Column<long>(type:"bigint",nullable:false),
            FromStatus=table.Column<byte>(type:"tinyint",nullable:true),
            ToStatus=table.Column<byte>(type:"tinyint",nullable:false),
            Actor=table.Column<byte>(type:"tinyint",nullable:false),
            ActorId=table.Column<string>(type:"nvarchar(100)",maxLength:100,nullable:true),
            ActorLabel=table.Column<string>(type:"nvarchar(256)",maxLength:256,nullable:true),
            Reason=table.Column<string>(type:"nvarchar(500)",maxLength:500,nullable:true),
            RecordedUtc=table.Column<DateTime>(type:"datetime2",nullable:false)
        },constraints:table=>
        {
            table.PrimaryKey("PK_OrderStatusHistory",x=>x.Id);
            table.CheckConstraint("CK_OrderStatusHistory_Status","[ToStatus] IN (1, 2, 3, 4) AND (([FromStatus] IS NULL AND (([Actor] = 1 AND [ToStatus] = 1) OR [Actor] = 5)) OR ([FromStatus] IS NOT NULL AND [FromStatus] = 1 AND (([ToStatus] = 2 AND [Actor] IN (1, 2)) OR ([ToStatus] = 3 AND [Actor] = 3) OR ([ToStatus] = 4 AND [Actor] = 4))))");
            table.CheckConstraint("CK_OrderStatusHistory_Actor","[Actor] IN (1, 2, 3, 4, 5) AND (([Actor] IN (1, 2) AND [ActorId] IS NOT NULL AND LEN([ActorId]) > 0) OR ([Actor] IN (3, 4, 5) AND [ActorId] IS NULL)) AND ([Actor] <> 2 OR ([ActorLabel] IS NOT NULL AND LEN([ActorLabel]) > 0 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0))");
            table.ForeignKey("FK_OrderStatusHistory_Orders",x=>x.OrderId,principalSchema:"dbo",principalTable:"Orders",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_OrderStatusHistory_OrderId_Id",schema:"dbo",table:"OrderStatusHistory",columns:new[]{"OrderId","Id"});
        // An existing order gets its current state, observed at migration time.
        // Never reconstruct missing history or attribute it to a made-up actor.
        migrationBuilder.Sql("""
            INSERT INTO dbo.OrderStatusHistory(OrderId,FromStatus,ToStatus,Actor,ActorId,ActorLabel,Reason,RecordedUtc)
            SELECT Id,NULL,Status,5,NULL,NULL,N'وضعیت موجود هنگام ارتقا ثبت شد؛ تاریخچه قبلی در دسترس نیست.',SYSUTCDATETIME()
            FROM dbo.Orders;
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name:"OrderStatusHistory",schema:"dbo");
    }
}
