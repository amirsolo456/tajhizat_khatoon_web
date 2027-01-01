/* Integration regression for the prototype, on a fresh seeded disposable
   schema24 database only. Creates synthetic CI data; never run on a real DB. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'KhatoonDisposableCi' OR OBJECT_ID(N'dbo.PostStockPurchaseReceipt',N'P') IS NULL
    THROW 51180, 'Disposable stock receipt prototype database required.', 1;
IF EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts) OR EXISTS(SELECT 1 FROM dbo.Warehouses WHERE Code LIKE N'CI-INV-032%')
    THROW 51180, 'Fresh regression fixture required.', 1;
DECLARE @admin bigint=(SELECT TOP(1) u.Id FROM dbo.AdminUsers u JOIN dbo.AdminUserRoles ur ON ur.UserId=u.Id JOIN dbo.AdminRoles r ON r.Id=ur.RoleId WHERE r.NormalizedName=N'ADMINISTRATOR' ORDER BY u.Id);
DECLARE @variants TABLE(Id bigint PRIMARY KEY);
INSERT @variants SELECT TOP(2) v.Id FROM dbo.ProductVariants v JOIN dbo.Products p ON p.Id=v.ProductId
WHERE v.IsArchived=0 AND p.IsArchived=0 AND LEN(v.Sku) BETWEEN 1 AND 200 AND LEN(p.PersianName) BETWEEN 1 AND 400 ORDER BY v.Id;
DECLARE @p1 bigint=(SELECT MIN(Id) FROM @variants), @p2 bigint=(SELECT MAX(Id) FROM @variants);
IF @admin IS NULL OR (SELECT COUNT(*) FROM @variants)<>2 THROW 51180, 'Seeded admin and two product variants required.', 1;
DECLARE @date date=CONVERT(date,DATEADD(MINUTE,210,SYSUTCDATETIME()));
DECLARE @now datetime2=SYSUTCDATETIME();
INSERT dbo.Warehouses(Name,Code,CreatedUtc,ModifiedUtc,IsActive,IsArchived) VALUES
(N'CI stock receipt A',N'CI-INV-032-A',@now,@now,1,0),
(N'CI stock receipt B',N'CI-INV-032-B',@now,@now,1,0),
(N'CI inactive',N'CI-INV-032-OFF',@now,@now,0,0),
(N'CI stock receipt concurrency',N'CI-INV-032-CONCURRENT',@now,@now,1,0);
DECLARE @w1 bigint=(SELECT Id FROM dbo.Warehouses WHERE Code=N'CI-INV-032-A'),
        @w2 bigint=(SELECT Id FROM dbo.Warehouses WHERE Code=N'CI-INV-032-B'),
        @off bigint=(SELECT Id FROM dbo.Warehouses WHERE Code=N'CI-INV-032-OFF');
DECLARE @orders bigint=(SELECT COUNT_BIG(*) FROM dbo.Orders), @reservations bigint=(SELECT COUNT_BIG(*) FROM dbo.OrderReservations),
        @payments bigint=(SELECT COUNT_BIG(*) FROM dbo.PaymentAttempts), @fulfillment bigint=(SELECT COUNT_BIG(*) FROM dbo.OrderFulfillmentEvents);
DECLARE @op uniqueidentifier=NEWID(), @op2 uniqueidentifier=NEWID(), @bad uniqueidentifier=NEWID();
DECLARE @first dbo.StockPurchaseReceiptInput;
INSERT @first VALUES (1,@p1,@w1,2,1250000,NULL),(2,@p2,@w2,3,2300000,NULL);
EXEC dbo.PostStockPurchaseReceipt @op,N'CI disposable supplier',N'CI-001',@date,@admin,@first;
IF NOT EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts WHERE OperationId=@op AND TotalCostIrr=9400000 AND LineCount=2 AND AdministratorId=@admin)
    OR (SELECT COUNT(*) FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@op)<>2
    OR NOT EXISTS(SELECT 1 FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@op AND LineNumber=1 AND ProductVariantId=@p1 AND WarehouseId=@w1 AND Quantity=2 AND UnitCostIrr=1250000 AND LineTotalIrr=2500000)
    OR NOT EXISTS(SELECT 1 FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@op AND LineNumber=2 AND ProductVariantId=@p2 AND WarehouseId=@w2 AND Quantity=3 AND UnitCostIrr=2300000 AND LineTotalIrr=6900000)
    OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances WHERE ProductVariantId=@p1 AND WarehouseId=@w1 AND OnHandQuantity=2 AND ReservedQuantity=0)
    OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances WHERE ProductVariantId=@p2 AND WarehouseId=@w2 AND OnHandQuantity=3 AND ReservedQuantity=0)
    OR (SELECT COUNT(*) FROM dbo.InventoryTransactions WHERE WarehouseId IN(@w1,@w2))<>2
    THROW 51181, 'First purchase receipt did not atomically capture both physical lines and costs.', 1;
PRINT 'PASS: multi-line purchase, exact IRR totals, new balance, one movement per line.';

EXEC dbo.PostStockPurchaseReceipt @op,N'CI disposable supplier',N'CI-001',@date,@admin,@first;
IF (SELECT COUNT(*) FROM dbo.StockPurchaseReceipts)<>1
   OR (SELECT COUNT(*) FROM dbo.InventoryTransactions WHERE WarehouseId IN(@w1,@w2))<>2
   OR (SELECT OnHandQuantity FROM dbo.InventoryBalances WHERE ProductVariantId=@p1 AND WarehouseId=@w1)<>2
   OR (SELECT OnHandQuantity FROM dbo.InventoryBalances WHERE ProductVariantId=@p2 AND WarehouseId=@w2)<>3
   THROW 51181, 'Duplicate purchase mutated stock or created extra receipt/movement.', 1;
PRINT 'PASS: exact retry is a no-op even with initial NULL rowversions.';
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @op,N'CI different supplier',N'CI-001',@date,@admin,@first;
    THROW 51181,'Different header reused the operation ID.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51107 THROW; END CATCH;
DECLARE @changed dbo.StockPurchaseReceiptInput;
INSERT @changed SELECT LineNumber,ProductVariantId,WarehouseId,Quantity,UnitCostIrr+1,ExpectedVersion FROM @first;
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @op,N'CI disposable supplier',N'CI-001',@date,@admin,@changed;
    THROW 51181,'Different amounts reused the operation ID.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51107 THROW; END CATCH;
PRINT 'PASS: same operation ID with changed supplier or cost is rejected.';

DECLARE @oldversion binary(8)=(SELECT RowVersion FROM dbo.InventoryBalances WHERE ProductVariantId=@p1 AND WarehouseId=@w1);
-- Disposable-only legacy reservation fixture (not an order; same pattern as
-- existing InventorySqlChecks). Purchase intake must preserve reservation.
UPDATE dbo.InventoryBalances SET ReservedQuantity=1 WHERE ProductVariantId=@p1 AND WarehouseId=@w1;
DECLARE @version binary(8)=(SELECT RowVersion FROM dbo.InventoryBalances WHERE ProductVariantId=@p1 AND WarehouseId=@w1);
DECLARE @mixedBad dbo.StockPurchaseReceiptInput;
INSERT @mixedBad VALUES (1,@p1,@w1,1,100,@version),(2,@p2,@off,1,100,NULL);
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @bad,N'CI disposable supplier',NULL,@date,@admin,@mixedBad;
    THROW 51181,'Mixed receipt accepted an inactive warehouse.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51108 THROW; END CATCH;
IF EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts WHERE OperationId=@bad)
   OR EXISTS(SELECT 1 FROM dbo.InventoryBalances WHERE WarehouseId=@off)
   OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances WHERE ProductVariantId=@p1 AND WarehouseId=@w1 AND OnHandQuantity=2 AND ReservedQuantity=1 AND RowVersion=@version)
   OR (SELECT COUNT(*) FROM dbo.InventoryTransactions WHERE WarehouseId IN(@w1,@w2,@off))<>2
   THROW 51181, 'Invalid second line leaked a change in first pair or ledger.', 1;
PRINT 'PASS: bad second line leaves every pair, rowversion, header and movement unchanged.';
DECLARE @stale dbo.StockPurchaseReceiptInput;
INSERT @stale VALUES(1,@p1,@w1,1,100,@oldversion);
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @bad,N'CI disposable supplier',NULL,@date,@admin,@stale;
    THROW 51181,'Stale rowversion accepted.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51109 THROW; END CATCH;
DECLARE @missingRev dbo.StockPurchaseReceiptInput;
INSERT @missingRev VALUES(1,@p1,@w1,1,100,NULL);
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @bad,N'CI disposable supplier',NULL,@date,@admin,@missingRev;
    THROW 51181,'Existing pair accepted missing rowversion.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51109 THROW; END CATCH;
PRINT 'PASS: stale and missing existing-pair revision are rejected.';
DECLARE @overflow dbo.StockPurchaseReceiptInput;
INSERT @overflow VALUES(1,@p1,@w1,2147483647,9223372036854775807,@version);
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @bad,N'CI disposable supplier',NULL,@date,@admin,@overflow;
    THROW 51181,'Overflowing invoice accepted.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51104 THROW; END CATCH;
DECLARE @zero dbo.StockPurchaseReceiptInput;
INSERT @zero VALUES(1,@p1,@w1,0,100,@version);
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @bad,N'CI disposable supplier',NULL,@date,@admin,@zero;
    THROW 51181,'Zero quantity accepted.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51104 THROW; END CATCH;
DECLARE @valid dbo.StockPurchaseReceiptInput;
INSERT @valid VALUES(1,@p1,@w1,4,100000,@version),(2,@p2,@w1,1,200000,NULL);
BEGIN TRY
    EXEC dbo.PostStockPurchaseReceipt @bad,N'CI disposable supplier',NULL,@date,9223372036854775807,@valid;
    THROW 51181,'Unknown administrator accepted.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51106 THROW; END CATCH;
DECLARE @duplicatePair dbo.StockPurchaseReceiptInput;
BEGIN TRY
    INSERT @duplicatePair VALUES(1,@p1,@w1,1,100,@version),(2,@p1,@w1,1,200,@version);
    THROW 51181,'Duplicate pair accepted by the input contract.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER() NOT IN (2601,2627) THROW; END CATCH;
PRINT 'PASS: overflow, zero quantity, invalid actor and duplicate pair rejected.';
EXEC dbo.PostStockPurchaseReceipt @op2,N'CI disposable supplier',NULL,@date,@admin,@valid;
IF NOT EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts WHERE OperationId=@op2 AND TotalCostIrr=600000 AND LineCount=2)
   OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances WHERE ProductVariantId=@p1 AND WarehouseId=@w1 AND OnHandQuantity=6 AND ReservedQuantity=1 AND RowVersion<>@version)
   OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances WHERE ProductVariantId=@p2 AND WarehouseId=@w1 AND OnHandQuantity=1 AND ReservedQuantity=0)
   OR (SELECT COUNT(*) FROM dbo.InventoryTransactions WHERE WarehouseId IN(@w1,@w2,@off))<>4
   OR EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts WHERE OperationId=@bad)
   THROW 51181,'Valid second purchase not committed atomically or reservation changed.',1;
PRINT 'PASS: existing-pair update and first balance both commit; reservations unchanged.';
BEGIN TRY
    UPDATE dbo.StockPurchaseReceipts SET SupplierName=N'wrong' WHERE OperationId=@op;
    THROW 51181,'Header edited.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51101 THROW; END CATCH;
BEGIN TRY
    UPDATE dbo.StockPurchaseReceiptLines SET UnitCostIrr=1 WHERE OperationId=@op AND LineNumber=1;
    THROW 51181,'Line edited.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51101 THROW; END CATCH;
BEGIN TRY
    DELETE dbo.StockPurchaseReceiptLines WHERE OperationId=@op AND LineNumber=1;
    THROW 51181,'Line deleted.',1;
END TRY BEGIN CATCH IF ERROR_NUMBER()<>51101 THROW; END CATCH;
IF NOT EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts WHERE OperationId=@op AND SupplierName=N'CI disposable supplier')
   OR (SELECT COUNT(*) FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@op)<>2
   OR NOT EXISTS(SELECT 1 FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId=@op AND LineNumber=1 AND UnitCostIrr=1250000)
   THROW 51181,'Immutable receipt data changed.',1;
PRINT 'PASS: header/line edits and line deletion rejected.';
IF (SELECT COUNT_BIG(*) FROM dbo.Orders)<>@orders OR (SELECT COUNT_BIG(*) FROM dbo.OrderReservations)<>@reservations
   OR (SELECT COUNT_BIG(*) FROM dbo.PaymentAttempts)<>@payments OR (SELECT COUNT_BIG(*) FROM dbo.OrderFulfillmentEvents)<>@fulfillment
   OR (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)<>24
   THROW 51181,'Prototype changed order/payment/fulfillment records or EF history.',1;
PRINT 'PASS: order/payment/fulfillment rows untouched; schema24 history unchanged.';
