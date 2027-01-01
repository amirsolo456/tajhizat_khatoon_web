#!/usr/bin/env bash
# Integration concurrency check. The only destination is the ephemeral CI
# container and disposable database provisioned by the dedicated workflow.
set -euo pipefail
: "${STOCK_INVOICE_CI_PASSWORD:?Ephemeral disposable database password required}"
[[ "${STOCK_INVOICE_CI_RUN:-}" == 'disposable-only' ]] || { echo 'Refuse non-CI context'; exit 2; }
sql() {
  docker exec -i -e "SQLCMDPASSWORD=$STOCK_INVOICE_CI_PASSWORD" khatoon-stock-invoice-ci \
    /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -d KhatoonDisposableCi -b -h -1 -W "$@"
}
# Hardcode independent, fresh fixture identities; no real order IDs or credentials.
common="SET NOCOUNT ON; DECLARE @a bigint=(SELECT TOP(1) u.Id FROM dbo.AdminUsers u JOIN dbo.AdminUserRoles ur ON ur.UserId=u.Id JOIN dbo.AdminRoles r ON r.Id=ur.RoleId WHERE r.NormalizedName=N'ADMINISTRATOR' ORDER BY u.Id), @v bigint=(SELECT TOP(1) v.Id FROM dbo.ProductVariants v JOIN dbo.Products p ON p.Id=v.ProductId WHERE v.IsArchived=0 AND p.IsArchived=0 ORDER BY v.Id), @w bigint=(SELECT Id FROM dbo.Warehouses WHERE Code=N'CI-INV-032-CONCURRENT'), @d date=CONVERT(date,DATEADD(MINUTE,210,SYSUTCDATETIME())); DECLARE @l dbo.StockPurchaseReceiptInput;"
[[ "$(sql -Q "SET NOCOUNT ON; SELECT CASE WHEN DB_NAME()=N'KhatoonDisposableCi' AND OBJECT_ID(N'dbo.PostStockPurchaseReceipt',N'P') IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.Warehouses WHERE Code=N'CI-INV-032-CONCURRENT') THEN 1 ELSE 0 END;" | tr -d '\r[:space:]')" == 1 ]]
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
op1='32000000-0000-0000-0000-000000000001'
q="$common INSERT @l VALUES (1,@v,@w,2,100,NULL); EXEC dbo.PostStockPurchaseReceipt '$op1',N'CI-only concurrent supplier',NULL,@d,@a,@l;"
sql -Q "$q" >"$work/one.log" 2>&1 & a=$!
sql -Q "$q" >"$work/two.log" 2>&1 & b=$!
set +e; wait "$a"; ar=$?; wait "$b"; br=$?; set -e
if [[ $ar != 0 || $br != 0 ]]; then cat "$work/one.log" "$work/two.log"; exit 1; fi
# Check that the two success receipts explicitly distinguish new/duplicate.
[[ "$(cat "$work/one.log" "$work/two.log" | grep -Eic "^$op1[[:space:]]+0[[:space:]]+200[[:space:]]*$")" == 1 ]]
[[ "$(cat "$work/one.log" "$work/two.log" | grep -Eic "^$op1[[:space:]]+1[[:space:]]+200[[:space:]]*$")" == 1 ]]
sql -Q "SET NOCOUNT ON; IF (SELECT COUNT(*) FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId='$op1')<>1 OR (SELECT COUNT(*) FROM dbo.StockPurchaseReceipts WHERE OperationId='$op1')<>1 OR (SELECT COUNT(*) FROM dbo.InventoryTransactions m JOIN dbo.Warehouses w ON w.Id=m.WarehouseId WHERE w.Code=N'CI-INV-032-CONCURRENT')<>1 OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances b JOIN dbo.Warehouses w ON w.Id=b.WarehouseId WHERE w.Code=N'CI-INV-032-CONCURRENT' AND b.OnHandQuantity=2 AND b.ReservedQuantity=0) THROW 51181,'Concurrent duplicate mutated twice',1; PRINT 'PASS: two identical simultaneous calls yield one durable invoice and movement.';"
rev="$(sql -Q "SET NOCOUNT ON; SELECT CONVERT(varchar(16),CONVERT(binary(8),b.RowVersion),2) FROM dbo.InventoryBalances b JOIN dbo.Warehouses w ON w.Id=b.WarehouseId WHERE w.Code=N'CI-INV-032-CONCURRENT';" | tr -d '\r[:space:]')"
[[ "$rev" =~ ^[0-9a-fA-F]{16}$ ]] || { echo "Unexpected disposable rowversion length: ${#rev}"; exit 1; }
rev="0x$rev"
op2='32000000-0000-0000-0000-000000000002'; op3='32000000-0000-0000-0000-000000000003'
q2="$common INSERT @l VALUES(1,@v,@w,5,100,$rev); EXEC dbo.PostStockPurchaseReceipt '$op2',N'CI-only concurrent supplier',NULL,@d,@a,@l;"
q3="$common INSERT @l VALUES(1,@v,@w,5,100,$rev); EXEC dbo.PostStockPurchaseReceipt '$op3',N'CI-only concurrent supplier',NULL,@d,@a,@l;"
sql -Q "$q2" >"$work/three.log" 2>&1 & a=$!
sql -Q "$q3" >"$work/four.log" 2>&1 & b=$!
set +e; wait "$a"; ar=$?; wait "$b"; br=$?; set -e
if [[ $ar == 0 && $br != 0 ]]; then grep -q '51109' "$work/four.log"
elif [[ $ar != 0 && $br == 0 ]]; then grep -q '51109' "$work/three.log"
else cat "$work/three.log" "$work/four.log"; exit 1; fi
sql -Q "SET NOCOUNT ON; IF (SELECT COUNT(*) FROM dbo.StockPurchaseReceipts WHERE OperationId IN('$op2','$op3'))<>1 OR (SELECT COUNT(*) FROM dbo.StockPurchaseReceiptLineDetails WHERE OperationId IN('$op2','$op3'))<>1 OR (SELECT COUNT(*) FROM dbo.InventoryTransactions m JOIN dbo.Warehouses w ON w.Id=m.WarehouseId WHERE w.Code=N'CI-INV-032-CONCURRENT')<>2 OR NOT EXISTS(SELECT 1 FROM dbo.InventoryBalances b JOIN dbo.Warehouses w ON w.Id=b.WarehouseId WHERE w.Code=N'CI-INV-032-CONCURRENT' AND b.OnHandQuantity=7 AND b.ReservedQuantity=0) THROW 51181,'Competing stock request failed exactly-once stock invariant',1; PRINT 'PASS: different simultaneous receipts sharing a stale rowversion commit only one.';"
