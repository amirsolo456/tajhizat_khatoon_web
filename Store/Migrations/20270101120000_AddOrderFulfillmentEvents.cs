using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable

namespace Store.Migrations;

public partial class AddOrderFulfillmentEvents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"OrderFulfillmentEvents",schema:"dbo",columns: table => new
        {
            Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            OrderId=table.Column<long>(type:"bigint",nullable:false),
            AdministratorId=table.Column<long>(type:"bigint",nullable:false),
            Sequence=table.Column<byte>(type:"tinyint",nullable:false),
            Kind=table.Column<byte>(type:"tinyint",nullable:false),
            State=table.Column<byte>(type:"tinyint",nullable:false),
            PreviousId=table.Column<Guid>(type:"uniqueidentifier",nullable:true),
            Carrier=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:true),
            Tracking=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:true),
            RecordedUtc=table.Column<DateTime>(type:"datetime2",nullable:false)
        },constraints: table=>
        {
            table.PrimaryKey("PK_OrderFulfillmentEvents",x=>x.Id);
            table.UniqueConstraint("AK_OrderFulfillmentEvents_Id_OrderId",x=>new{x.Id,x.OrderId});
            table.CheckConstraint("CK_OrderFulfillmentEvents_Chain","(([Sequence] = 1 AND [State] = 1 AND [PreviousId] IS NULL) OR ([Sequence] = 2 AND [PreviousId] IS NOT NULL AND (([Kind] = 1 AND [State] = 2) OR ([Kind] = 2 AND [State] = 4))) OR ([Sequence] = 3 AND [PreviousId] IS NOT NULL AND (([Kind] = 1 AND [State] = 3) OR ([Kind] = 2 AND [State] = 5)))) AND [Kind] IN (1, 2)");
            table.CheckConstraint("CK_OrderFulfillmentEvents_Details","(([State] = 2 AND [Carrier] IS NOT NULL AND LEN([Carrier]) BETWEEN 1 AND 80 AND [Tracking] IS NOT NULL AND LEN([Tracking]) BETWEEN 4 AND 80 AND [Tracking] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-zA-Z0-9-]%') OR ([State] <> 2 AND [Carrier] IS NULL AND [Tracking] IS NULL))");
            table.CheckConstraint("CK_OrderFulfillmentEvents_Identity","[OrderId] > 0 AND [AdministratorId] > 0 AND [Id] <> '00000000-0000-0000-0000-000000000000' AND ([PreviousId] IS NULL OR ([PreviousId] <> [Id] AND [PreviousId] <> '00000000-0000-0000-0000-000000000000'))");
            table.ForeignKey(name:"FK_OrderFulfillmentEvents_Orders",column:x=>x.OrderId,principalSchema:"dbo",principalTable:"Orders",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey(name:"FK_OrderFulfillmentEvents_AdminUsers",column:x=>x.AdministratorId,principalSchema:"dbo",principalTable:"AdminUsers",principalColumn:"Id",onDelete:ReferentialAction.NoAction);
            table.ForeignKey(name:"FK_OrderFulfillmentEvents_Previous",columns:x=>new{x.PreviousId,x.OrderId},principalSchema:"dbo",principalTable:"OrderFulfillmentEvents",principalColumns:new[]{"Id","OrderId"},onDelete:ReferentialAction.NoAction);
        });
        migrationBuilder.CreateIndex(name:"IX_OrderFulfillmentEvents_AdministratorId",schema:"dbo",table:"OrderFulfillmentEvents",column:"AdministratorId");
        migrationBuilder.CreateIndex(name:"IX_OrderFulfillmentEvents_OrderId_Sequence",schema:"dbo",table:"OrderFulfillmentEvents",columns:new[]{"OrderId","Sequence"},unique:true);
        migrationBuilder.CreateIndex(name:"IX_OrderFulfillmentEvents_OrderId_State",schema:"dbo",table:"OrderFulfillmentEvents",columns:new[]{"OrderId","State"},unique:true);
        migrationBuilder.CreateIndex(name:"IX_OrderFulfillmentEvents_PreviousId_OrderId",schema:"dbo",table:"OrderFulfillmentEvents",columns:new[]{"PreviousId","OrderId"});
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.OrderFulfillmentEvents) THROW 51000, 'Fulfillment history exists; downgrade forbidden.', 1;");
        migrationBuilder.DropTable(name:"OrderFulfillmentEvents",schema:"dbo");
    }
}
