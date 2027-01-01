using Microsoft.EntityFrameworkCore.Migrations;
namespace Store.Migrations;

public partial class AddStockPurchaseReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
        IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) <> 24
        OR NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'20270101150000_AddMinimumOrderQuantity')
        THROW 51100, 'Expected schema24 before installing purchase receipt tables.', 1;
        CREATE TABLE dbo.StockPurchaseReceipts (
            OperationId uniqueidentifier NOT NULL CONSTRAINT PK_StockPurchaseReceipts PRIMARY KEY,
            SupplierName nvarchar(200) NOT NULL,
            SupplierInvoiceNumber nvarchar(100) NULL,
            PurchaseDate date NOT NULL,
            AdministratorId bigint NOT NULL,
            CreatedUtc datetime2 NOT NULL,
            LineCount int NOT NULL,
            TotalCostIrr bigint NOT NULL,
            CONSTRAINT FK_StockPurchaseReceipts_AdminUsers FOREIGN KEY (AdministratorId) REFERENCES dbo.AdminUsers(Id),
            CONSTRAINT CK_StockPurchaseReceipts_Supplier CHECK (LEN(SupplierName) BETWEEN 1 AND 200 AND (SupplierInvoiceNumber IS NULL OR LEN(SupplierInvoiceNumber) BETWEEN 1 AND 100)),
            CONSTRAINT CK_StockPurchaseReceipts_Amounts CHECK (LineCount BETWEEN 1 AND 50 AND TotalCostIrr > 0)
        );
        CREATE INDEX IX_StockPurchaseReceipts_PurchaseDate ON dbo.StockPurchaseReceipts(PurchaseDate DESC, OperationId);
        CREATE INDEX IX_StockPurchaseReceipts_AdministratorId ON dbo.StockPurchaseReceipts(AdministratorId);
        
        -- Quantity, variant and warehouse are represented ONCE, by the linked immutable
        -- existing InventoryTransaction. The view exposes them as normal invoice lines.
        -- These display snapshots preserve historical names even if the catalog changes.
        CREATE TABLE dbo.StockPurchaseReceiptLines (
            OperationId uniqueidentifier NOT NULL,
            LineNumber tinyint NOT NULL,
            MovementId bigint NOT NULL,
            ProductName nvarchar(400) NOT NULL,
            Sku nvarchar(200) NOT NULL,
            WarehouseName nvarchar(400) NOT NULL,
            UnitCostIrr bigint NOT NULL,
            CONSTRAINT PK_StockPurchaseReceiptLines PRIMARY KEY (OperationId, LineNumber),
            CONSTRAINT FK_StockPurchaseReceiptLines_Receipts FOREIGN KEY (OperationId) REFERENCES dbo.StockPurchaseReceipts(OperationId),
            CONSTRAINT FK_StockPurchaseReceiptLines_InventoryTransactions FOREIGN KEY (MovementId) REFERENCES dbo.InventoryTransactions(Id),
            CONSTRAINT CK_StockPurchaseReceiptLines_Values CHECK (LineNumber BETWEEN 1 AND 50 AND UnitCostIrr > 0 AND LEN(ProductName)>0 AND LEN(Sku)>0 AND LEN(WarehouseName)>0)
        );
        
        CREATE UNIQUE INDEX UQ_StockPurchaseReceiptLines_Movement ON dbo.StockPurchaseReceiptLines(MovementId);
        
        -- Type rejects duplicate lines and duplicate (variant, warehouse) pairs before
        -- any write. Exact rowversion of the previously displayed pair; NULL only if
        -- the pair did not exist. Every posted line represents positive physical stock.
        EXEC sys.sp_executesql N'CREATE TYPE dbo.StockPurchaseReceiptInput AS TABLE (
            LineNumber tinyint NOT NULL PRIMARY KEY,
            ProductVariantId bigint NOT NULL,
            WarehouseId bigint NOT NULL,
            Quantity int NOT NULL,
            UnitCostIrr bigint NOT NULL,
            ExpectedVersion binary(8) NULL,
            UNIQUE (ProductVariantId, WarehouseId)
        );';
        
        EXEC sys.sp_executesql N'CREATE VIEW dbo.StockPurchaseReceiptLineDetails AS
        SELECT l.OperationId, l.LineNumber, l.MovementId, m.ProductVariantId, m.WarehouseId,
               m.QuantityDelta AS Quantity, l.UnitCostIrr,
               CONVERT(decimal(38,0),m.QuantityDelta) * l.UnitCostIrr AS LineTotalIrr,
               l.ProductName, l.Sku, l.WarehouseName
        FROM dbo.StockPurchaseReceiptLines l
        JOIN dbo.InventoryTransactions m ON m.Id = l.MovementId;';
        
        EXEC sys.sp_executesql N'CREATE TRIGGER dbo.TR_StockPurchaseReceipts_Immutable ON dbo.StockPurchaseReceipts
        AFTER UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            THROW 51101, ''Stock receipt header is immutable.'', 1;
        END;';
        
        EXEC sys.sp_executesql N'CREATE TRIGGER dbo.TR_StockPurchaseReceiptLines_Immutable ON dbo.StockPurchaseReceiptLines
        AFTER UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            THROW 51101, ''Stock receipt line is immutable.'', 1;
        END;';
        
        EXEC sys.sp_executesql N'-- The full set of lines must be written in one statement. A later append to an
        -- already complete invoice violates the immutable expected count/total.
        -- Deliberately no trigger on the existing inventory table: EF SQL Server
        -- INSERT OUTPUT behavior for normal inventory would otherwise need changing.
        CREATE TRIGGER dbo.TR_StockPurchaseReceiptLines_Validate ON dbo.StockPurchaseReceiptLines
        AFTER INSERT AS
        BEGIN
            SET NOCOUNT ON;
            IF EXISTS (
                SELECT 1 FROM inserted x JOIN dbo.InventoryTransactions m ON m.Id=x.MovementId
                WHERE m.TransactionType COLLATE Latin1_General_100_BIN2 <> N''Intake''
                   OR m.QuantityDelta <= 0 OR m.QuantityDelta > 2147483647
                   OR m.Reference IS NULL OR m.Reference COLLATE Latin1_General_100_BIN2 <>
                      CONCAT(N''032P|'', CONVERT(nvarchar(36),x.OperationId), N''|'', x.LineNumber) COLLATE Latin1_General_100_BIN2
            ) THROW 51102, ''Receipt line must reference its own positive intake movement.'', 1;
            IF EXISTS (
                SELECT 1 FROM (SELECT DISTINCT OperationId FROM inserted) i
                JOIN dbo.StockPurchaseReceipts h ON h.OperationId=i.OperationId
                CROSS APPLY (
                    SELECT COUNT(*) AS ActualCount, SUM(v.LineTotalIrr) AS ActualTotal
                    FROM dbo.StockPurchaseReceiptLineDetails v WHERE v.OperationId=h.OperationId
                ) a
                WHERE a.ActualCount<>h.LineCount OR a.ActualTotal<>h.TotalCostIrr
            ) THROW 51102, ''Receipt count or cost does not match its immutable header.'', 1;
        END;';
        
        EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.PostStockPurchaseReceipt
            @OperationId uniqueidentifier,
            @SupplierName nvarchar(4000),
            @SupplierInvoiceNumber nvarchar(4000),
            @PurchaseDate date,
            @AdministratorId bigint,
            @Lines dbo.StockPurchaseReceiptInput READONLY
        AS
        BEGIN
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            IF @@TRANCOUNT <> 0 THROW 51103, ''Stock purchase owns its transaction; ambient transaction forbidden.'', 1;
            SET @SupplierName=LTRIM(RTRIM(@SupplierName));
            SET @SupplierInvoiceNumber=NULLIF(LTRIM(RTRIM(@SupplierInvoiceNumber)),N'''');
            DECLARE @count int=(SELECT COUNT(*) FROM @Lines), @total decimal(38,0);
            IF @OperationId IS NULL OR @OperationId=''00000000-0000-0000-0000-000000000000''
               OR @AdministratorId IS NULL OR @AdministratorId<=0 OR @SupplierName IS NULL
               OR LEN(@SupplierName) NOT BETWEEN 1 AND 200 OR LEN(@SupplierInvoiceNumber)>100
               OR @PurchaseDate IS NULL OR @PurchaseDate<''19000101''
               OR @PurchaseDate>CONVERT(date,DATEADD(MINUTE,210,SYSUTCDATETIME()))
               OR @count NOT BETWEEN 1 AND 50
               OR (SELECT MIN(LineNumber) FROM @Lines)<>1 OR (SELECT MAX(LineNumber) FROM @Lines)<>@count
               OR EXISTS (SELECT 1 FROM @Lines WHERE Quantity<=0 OR UnitCostIrr<=0 OR ProductVariantId<=0 OR WarehouseId<=0)
                THROW 51104, ''Invalid purchase header, date, line, quantity or unit cost.'', 1;
            SELECT @total=SUM(CONVERT(decimal(38,0),Quantity)*UnitCostIrr) FROM @Lines;
            IF @total IS NULL OR @total>9223372036854775807 THROW 51104, ''Invoice total exceeds bigint.'', 1;
        
            SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
            BEGIN TRY
                BEGIN TRANSACTION;
                DECLARE @lock int;
                -- Same ORDER as existing InventoryService and OrderSettingsService.
                EXEC @lock=sys.sp_getapplock @Resource=N''KhatoonOrder:reservation'', @LockMode=''Exclusive'', @LockOwner=''Transaction'', @LockTimeout=10000;
                IF @lock<0 THROW 51105, ''Order inventory lock unavailable.'', 1;
                IF NOT EXISTS (
                    SELECT 1 FROM dbo.AdminUsers u
                    JOIN dbo.AdminUserRoles ur ON ur.UserId=u.Id JOIN dbo.AdminRoles r ON r.Id=ur.RoleId
                    WHERE u.Id=@AdministratorId AND r.NormalizedName=N''ADMINISTRATOR''
                ) THROW 51106, ''Administrator role is required.'', 1;
        
                -- Check globally unique operation identity BEFORE checking old rowversions.
                -- Replaying identical committed commercial data is a successful no-op.
                -- Stale rowversion is a concurrency hint, not a new business fact.
                IF EXISTS (SELECT 1 FROM dbo.StockPurchaseReceipts WHERE OperationId=@OperationId)
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM dbo.StockPurchaseReceipts h WHERE h.OperationId=@OperationId
                        AND h.AdministratorId=@AdministratorId AND h.PurchaseDate=@PurchaseDate
                        AND h.SupplierName COLLATE Latin1_General_100_BIN2=@SupplierName COLLATE Latin1_General_100_BIN2
                        AND ((h.SupplierInvoiceNumber IS NULL AND @SupplierInvoiceNumber IS NULL)
                            OR h.SupplierInvoiceNumber COLLATE Latin1_General_100_BIN2=@SupplierInvoiceNumber COLLATE Latin1_General_100_BIN2)
                        AND h.LineCount=@count AND h.TotalCostIrr=@total
                    ) OR EXISTS (
                        SELECT LineNumber,ProductVariantId,WarehouseId,Quantity,UnitCostIrr FROM @Lines
                        EXCEPT
                        SELECT LineNumber,ProductVariantId,WarehouseId,Quantity,UnitCostIrr
                        FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@OperationId
                    ) OR EXISTS (
                        SELECT LineNumber,ProductVariantId,WarehouseId,Quantity,UnitCostIrr
                        FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@OperationId
                        EXCEPT
                        SELECT LineNumber,ProductVariantId,WarehouseId,Quantity,UnitCostIrr FROM @Lines
                    ) THROW 51107, ''Operation ID is bound to a different purchase.'', 1;
                    COMMIT TRANSACTION;
                    SELECT @OperationId AS OperationId, CONVERT(bit,1) AS Duplicate, CONVERT(bigint,@total) AS TotalCostIrr;
                    RETURN;
                END;
        
                DECLARE @variant bigint, @warehouse bigint, @resource nvarchar(255);
                DECLARE pair_locks CURSOR LOCAL FAST_FORWARD FOR
                    SELECT ProductVariantId,WarehouseId FROM @Lines ORDER BY ProductVariantId,WarehouseId;
                OPEN pair_locks;
                FETCH NEXT FROM pair_locks INTO @variant,@warehouse;
                WHILE @@FETCH_STATUS=0
                BEGIN
                    SET @resource=CONCAT(N''KhatoonInventory:'',@variant,N'':'',@warehouse);
                    EXEC @lock=sys.sp_getapplock @Resource=@resource, @LockMode=''Exclusive'', @LockOwner=''Transaction'', @LockTimeout=10000;
                    IF @lock<0 THROW 51105, ''Pair inventory lock unavailable.'', 1;
                    FETCH NEXT FROM pair_locks INTO @variant,@warehouse;
                END;
                CLOSE pair_locks;
                DEALLOCATE pair_locks;
        
                -- Resolve all submitted identifiers and capture immutable display names.
                IF EXISTS (
                    SELECT 1 FROM @Lines l
                    LEFT JOIN dbo.ProductVariants v ON v.Id=l.ProductVariantId
                    LEFT JOIN dbo.Products p ON p.Id=v.ProductId
                    LEFT JOIN dbo.Warehouses w ON w.Id=l.WarehouseId
                    WHERE v.Id IS NULL OR p.Id IS NULL OR w.Id IS NULL OR v.IsArchived=1
                       OR p.IsArchived=1 OR w.IsArchived=1 OR w.IsActive=0
                       OR LEN(p.PersianName) NOT BETWEEN 1 AND 400 OR DATALENGTH(p.PersianName)>800
                       OR LEN(v.Sku) NOT BETWEEN 1 AND 200 OR DATALENGTH(v.Sku)>400
                       OR LEN(w.Name) NOT BETWEEN 1 AND 400 OR DATALENGTH(w.Name)>800
                ) THROW 51108, ''Invalid or archived variant, product or inactive warehouse.'', 1;
                -- NULL expected version allows only a genuinely new balance. Existing
                -- reservations remain unchanged; detect inconsistent historical holds.
                IF EXISTS (
                    SELECT 1 FROM @Lines l
                    LEFT JOIN dbo.InventoryBalances b ON b.ProductVariantId=l.ProductVariantId AND b.WarehouseId=l.WarehouseId
                    WHERE (b.ProductVariantId IS NULL AND l.ExpectedVersion IS NOT NULL)
                       OR (b.ProductVariantId IS NOT NULL AND (l.ExpectedVersion IS NULL OR b.RowVersion<>l.ExpectedVersion
                           OR b.IsArchived=1 OR b.IsActive=0))
                ) THROW 51109, ''Stock balance changed; refresh the displayed rows.'', 1;
                IF EXISTS (
                    SELECT 1 FROM @Lines l JOIN dbo.InventoryBalances b ON b.ProductVariantId=l.ProductVariantId AND b.WarehouseId=l.WarehouseId
                    OUTER APPLY (SELECT SUM(CONVERT(decimal(38,0),r.Quantity)) AS Held
                                 FROM dbo.OrderReservations r WHERE r.ProductVariantId=l.ProductVariantId AND r.WarehouseId=l.WarehouseId AND r.Status=1) held
                    WHERE b.ReservedQuantity<COALESCE(held.Held,0) OR b.OnHandQuantity>9223372036854775807-CONVERT(bigint,l.Quantity)
                ) THROW 51110, ''Existing stock or reservation falls outside safe bounds.'', 1;
        
                DECLARE @now datetime2=SYSUTCDATETIME();
                UPDATE b SET OnHandQuantity=b.OnHandQuantity+l.Quantity, ModifiedUtc=@now
                FROM dbo.InventoryBalances b JOIN @Lines l ON b.ProductVariantId=l.ProductVariantId AND b.WarehouseId=l.WarehouseId;
                INSERT dbo.InventoryBalances(ProductVariantId,WarehouseId,OnHandQuantity,ReservedQuantity,CreatedUtc,ModifiedUtc,IsActive,IsArchived)
                SELECT l.ProductVariantId,l.WarehouseId,l.Quantity,0,@now,@now,1,0
                FROM @Lines l WHERE NOT EXISTS (SELECT 1 FROM dbo.InventoryBalances b WHERE b.ProductVariantId=l.ProductVariantId AND b.WarehouseId=l.WarehouseId);
        
                DECLARE @movements TABLE(MovementId bigint NOT NULL PRIMARY KEY, ProductVariantId bigint NOT NULL, WarehouseId bigint NOT NULL, UNIQUE(ProductVariantId,WarehouseId));
                INSERT dbo.InventoryTransactions(ProductVariantId,WarehouseId,QuantityDelta,TransactionType,Reference,CreatedUtc,ModifiedUtc,IsActive,IsArchived)
                OUTPUT inserted.Id,inserted.ProductVariantId,inserted.WarehouseId INTO @movements
                SELECT l.ProductVariantId,l.WarehouseId,l.Quantity,N''Intake'',CONCAT(N''032P|'',CONVERT(nvarchar(36),@OperationId),N''|'',l.LineNumber),@now,@now,1,0
                FROM @Lines l;
                INSERT dbo.StockPurchaseReceipts(OperationId,SupplierName,SupplierInvoiceNumber,PurchaseDate,AdministratorId,CreatedUtc,LineCount,TotalCostIrr)
                VALUES(@OperationId,@SupplierName,@SupplierInvoiceNumber,@PurchaseDate,@AdministratorId,@now,@count,CONVERT(bigint,@total));
                INSERT dbo.StockPurchaseReceiptLines(OperationId,LineNumber,MovementId,ProductName,Sku,WarehouseName,UnitCostIrr)
                SELECT @OperationId,l.LineNumber,m.MovementId,p.PersianName,v.Sku,w.Name,l.UnitCostIrr
                FROM @Lines l JOIN @movements m ON m.ProductVariantId=l.ProductVariantId AND m.WarehouseId=l.WarehouseId
                JOIN dbo.ProductVariants v ON v.Id=l.ProductVariantId JOIN dbo.Products p ON p.Id=v.ProductId JOIN dbo.Warehouses w ON w.Id=l.WarehouseId;
                COMMIT TRANSACTION;
                SELECT @OperationId AS OperationId, CONVERT(bit,0) AS Duplicate, CONVERT(bigint,@total) AS TotalCostIrr;
            END TRY
            BEGIN CATCH
                IF CURSOR_STATUS(''local'',''pair_locks'')>=0 CLOSE pair_locks;
                IF CURSOR_STATUS(''local'',''pair_locks'')>=-1 DEALLOCATE pair_locks;
                IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
                THROW;
            END CATCH;
        END;';
        
        -- No principal is added automatically: verified deployment explicitly binds
        -- only the existing non-owner SQL application user after the migration.
        CREATE ROLE KhatoonStockReceiptPosters AUTHORIZATION dbo;
        GRANT EXECUTE ON OBJECT::dbo.PostStockPurchaseReceipt TO KhatoonStockReceiptPosters;
        GRANT EXECUTE, REFERENCES ON TYPE::dbo.StockPurchaseReceiptInput TO KhatoonStockReceiptPosters;
        DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.StockPurchaseReceipts TO KhatoonStockReceiptPosters;
        DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.StockPurchaseReceiptLines TO KhatoonStockReceiptPosters;
        """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Only an entirely unused, unassigned, additive schema may be reversed.
        // Once receipt evidence or application role binding exists, never drop it.
        migrationBuilder.Sql("""
        DECLARE @stockLock int;
        EXEC @stockLock=sys.sp_getapplock @Resource=N'KhatoonOrder:reservation', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
        IF @stockLock<0 THROW 51100, 'Purchase receipt schema lock unavailable.', 1;
        IF EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts)
            OR EXISTS(SELECT 1 FROM dbo.StockPurchaseReceiptLines)
            OR EXISTS(SELECT 1 FROM dbo.InventoryTransactions WHERE Reference LIKE N'032P|%')
            OR EXISTS(SELECT 1 FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(N'KhatoonStockReceiptPosters'))
            THROW 51100, 'Purchase receipt evidence or application binding exists; downgrade forbidden.', 1;
        DROP PROCEDURE dbo.PostStockPurchaseReceipt;
        DROP VIEW dbo.StockPurchaseReceiptLineDetails;
        DROP TABLE dbo.StockPurchaseReceiptLines;
        DROP TABLE dbo.StockPurchaseReceipts;
        DROP TYPE dbo.StockPurchaseReceiptInput;
        DROP ROLE KhatoonStockReceiptPosters;
        """);
    }
}
