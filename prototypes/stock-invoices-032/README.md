# Purchase invoice / stock receipt – reviewed prototype (not production)

Scope: **an admin receives newly purchased stock and records its real invoice at the same time**. This is inventory provenance, not yet a statutory tax invoice, accounts payable, cash disbursement, customer order or accounting ledger. It is deliberately separate from the existing manual stock adjustment workflow.

Baseline: released store `f6c6151f575c8124c136fa673f7fbcc07c4dd21a` (24 EF migrations; local equivalent `4323ba2`). The original system already has `InventoryBalance` keyed by `(ProductVariantId, WarehouseId)`, physical/reserved quantities, rowversion, append-only `InventoryTransaction`, `AdminOnly` page policy, and a global reservation lock shared with order placement. This makes a stock-receipt document a natural additive feature; there is **no reason to recalculate existing stock, add fake suppliers, change payment/fulfillment, or rewrite old movements**.

## Proposed admin screens (Persian)

In **انبار و موجودی**, add a distinct action **ثبت فاکتور خرید** and a list/search link **فاکتورهای خرید**. Keep **ثبت گردش کالا** for non-purchase corrections, counts and other inventory reasons. Do not silently require invented supplier/price fields for those movements.

```
ثبت فاکتور خرید                                  [بازگشت به انبار]
تأمین‌کننده [ نام واقعی الزامی ]     شماره فاکتور تأمین‌کننده [ اختیاری ]
تاریخ فاکتور [ انتخاب تاریخ ]       تاریخ ثبت [ خودکار، فقط خواندنی ]

کالا و تنوع / SKU | انبار | موجودی فعلی | تعداد خرید | بهای واحد (تومان) | جمع (تومان)
[جستجو و انتخاب] | [...] |  ...      | [...]      | [۳٬۷۰۰٬۰۰۰]        | …
[ + افزودن سطر ]  [حذف سطر قبل از ثبت]
                                              جمع فاکتور: … تومان

[ثبت قطعی فاکتور و افزایش موجودی] [انصراف]
```

* Selector shows product **variant** and warehouse, not the SKU alone; filter/search without clearing other unsaved rows. Display archived products/warehouses as unavailable for new purchase. Inactive catalog variants can be restocked if not archived; the current stock workflow already permits this. Inactive warehouses and existing inactive/archived balances cannot receive purchase stock.
* Each distinct pair has exactly one line (1–50 lines). If a supplier invoice contains the same item at different costs, do not average costs automatically; first agree on a lot-level schema to preserve those costs. For now admin can create distinct actual receipts if that reflects the delivery, tied to the same optional supplier reference.
* Quantity is a positive integer; cost is positive and explicit in تومان. Server normalizes Persian/Arabic digits and uses existing exact formatted money-field handling; convert to integer IRR with checked arithmetic. Zero-price gifts and opening balance remain manual non-purchase receipts. Server recomputes total; posted calculated totals are never trusted. Use `BigInt` for browser previews, not floating point. Do not expose unit **purchase** cost to any customer/storefront endpoint.
* Invoice date is the real date on the external invoice, independent of immutable UTC intake time. Convert a Persian-friendly date selector to validated Gregorian `date`; accept historical values, reject future Iran-date. Do not use `DateTime.Now` from the browser.
* Each selection reads current stock rowversion; new pair has no version. Confirm once before posting. `OperationId` unique GUID is issued by the GET draft and preserved on retries. Display "فرم را تازه‌سازی کنید" on changed stock rather than automatically retrying an adjusted amount. On a lost response, retry the unchanged operation id and data; if committed already, redirect to existing receipt without adding anything.
* Page is admin-authenticated using existing Razor `AdminOnly` and anti-forgery on POST. Actor comes from authenticated `ClaimTypes.NameIdentifier`, never request fields; revalidate current Administrator role before mutation. GET/list/detail never writes. The SQL prototype checks role but **cannot** independently prove caller identity if given an arbitrary admin ID by a compromised SQL client. That trust boundary belongs in the authenticated ASP.NET service and database permission review.
* Receipt detail/list after save: receipt identifier, actual supplier, optional supplier invoice ref, date, timestamp, admin actor, product/warehouse snapshots, qty, unit cost and total. List by date and supplier/receipt; page results. Admin movement list displays a short **فاکتور خرید** link for `032P|operation|line`, with original movement intact. Do not expose these records publicly, include in product API or derive sale price from them.
* Supplier invoice number is optional and not globally unique (one supplier invoice may be delivered in portions; independent suppliers can use same number). For same supplier + reference warn in admin but do not silently deduplicate separate real receipts. Exactly-once mutation is keyed by operation id, not external invoice no, and exact prior header/line data are compared.
* Saved receipt is immutable: no edit/delete and no adjustment of cost/qty by inline form. Future separately audited return/reversal and accounting correction can link to original receipt while enforcing physical/reserved invariants; no automatic reversal, current invoice edits or negative cost rows.

## Data design and write boundary

`StockPurchaseReceipts` additive header: GUID primary key `OperationId`, required supplier name, optional supplier document reference, purchase date, current authenticated administrator FK, created UTC, immutable `LineCount` and exact `TotalCostIrr`.

`StockPurchaseReceiptLines`: `(OperationId, LineNumber)` composite PK, unique `MovementId` FK to `InventoryTransactions`, immutable product name/SKU/warehouse display snapshots, `UnitCostIrr`. Quantity and pair are **not duplicated**: they are read from the linked `InventoryTransaction` row, so one authoritative physical intake quantity and one cost record. The view `StockPurchaseReceiptLineDetails` presents the usual item lines and derives line total. One positive `Intake` movement per line, with `032P|<operation-guid>|<line number>` audit reference. Foreign keys are `NO ACTION`. Existing financial fields, ordered stock and ledger rows are untouched by schema install.

The test-only prototype uses a table-valued parameter and a stored procedure `PostStockPurchaseReceipt` to explore transaction rules. Production can instead use a single carefully implemented EF service that shares existing InventoryService/OrderSettingsService locks; choose one boundary, not both. Never call the existing `ApplyAsync` repeatedly as a batch: each invocation owns its own commit. That would let line 1 commit even if line 2 fails. All validation, all stock updates and all history inserts must be **one** transaction.

Lock order: begin owned transaction (serializable), acquire global `KhatoonOrder:reservation` using transaction owner, re-check role and operation receipt, acquire sorted `KhatoonInventory:{variant}:{warehouse}` locks, validate every pair, detect reserved-vs-held-order inconsistency and arithmetic overflow, then apply all balances/update or insert, append all movements, insert header and append all linked lines, commit. `ReservedQuantity` is never changed. No order or payment table updates. Roll back on any error; unknown commit outcomes are checked by retrying the exact same operation identity, not issuing a new GUID. The new tables have immutable update/delete triggers and an insert trigger validating complete line count, total and matching intake references. There is deliberately no new trigger on `InventoryTransactions` because existing EF SQL Server INSERT OUTPUT is incompatible with enabled triggers unless mappings are explicitly adjusted. The existing `KhatoonDbContext.Stamp` already rejects edits/deletes of movement entities; direct privileged SQL writes remain out of scope and must be restricted operationally. Before publication add application checks for receipt table immutability and permissions; review whether to expose only the procedure for writes or implement equivalent EF constraints/triggers (if EF writes to triggered tables, configure its SQL OUTPUT behavior and test it).

## Executable regression foundation (isolated only)

`01-disposable-schema.sql` installs prototype tables, type, view, guards and procedure in one SQL transaction. It refuses any database name other than `KhatoonDisposableCi`, requires exact schema24 migration boundary and a fresh prototype inventory, and **does not insert or modify `__EFMigrationsHistory`**. Nested DDL batches are constant trusted text, no user string interpolation. Neither script is referenced by `Store`, migrations, package manifests or production maintenance scripts. Do not copy them to the production server. They are not a deployment mechanism.

`02-disposable-regression.sql` seeds synthetic warehouse fixtures only in that disposable database. Checks two-line first intake and exact totals; duplicate and changed retry; mixed invalid pair atomicity; missing/stale rowversion; overflow/zero qty; unauthorized actor; existing plus new balance preserving reservation; immutable receipt headers/lines; orders, reservations, attempts, fulfillment and EF history unchanged.

`03-concurrency.sh` uses only the designated ephemeral `khatoon-stock-invoice-ci` Docker container. Two simultaneous identical requests commit once; distinct simultaneous requests with same stale rowversion permit only one commit and one new movement. No production addresses or credentials are accepted.

Dedicated `.github/workflows/stock-invoice-prototype.yml` runs only `feature/stock-invoices-032` pushes or manually dispatched runs. It builds exact store baseline, uses seeded isolated Microsoft SQL Server 2022 Developer container bound to loopback, fingerprints existing stock/movement/catalog/history across DDL, runs SQL regressions/concurrency then CHECKDB. The workflow has read-only GitHub permissions and emits no deployment artifact. Locally only shell/YAML/static review is available (no dotnet/sqlcmd/Docker in attached shell); actual CI must be run before considering integration.

## Required release gate before actual integration

1. Proven prototype CI including concurrency and CHECKDB. Review transaction and error-handling plus SQL permissions; keep `InventoryTransaction` immutable in the application.
2. Implement real admin entry points (GET/POST/list/detail, authenticated/CSRF, search, selected variant/warehouse revisions, server checked `Toman → IRR`; idempotency, error/refresh UX). Add EF model and a **new** generated additive migration 25. Deployable version must not use the prototype's disposable-only guard or assume auxiliary objects exist unless migration installed them. Add SQL test and actual browser/admin/auth regression incl customer denial, SKU/warehouse forgery, parallel POST, totals, selection/keyboard/mobile, ordinary manual adjustment unchanged.
3. Current `store-verification.yml`, `Start-LocalRehearsal.ps1`, `Upgrade-LocalMain007.ps1`, `KhatoonBackup.Common.ps1`, `KhatoonProductionReleaseSafety.ps1`, reviewed `Deploy-KhatoonSchemaUpgrade24.ps1` and multiple payment checks intentionally pin 24 migrations. Extend exact history intentionally, preserve existing 23→24 helper as version-specific, and create separate reviewed 24→25 (not rewrite old boundary). Backup/restore proof must include new immutable tables, counts, links and original product/stock/history; existing datasets and payment reconciliation stay unchanged, with no customer/offsite transfer. Review backward compatibility and refuse destructive downgrade if receipts exist. Ensure new source and target evidence and current protected configuration preserved.
4. Rehearse on restored schema24 backup or authorized disposable copy; owner reviews real supplier/cost data and actual UI. Only then plan new production deployment, not the current schema24 rollout.

No payment activation, actual supplier creation, purchase, real stock change, customer data access, production DB action or master publication happened from this prototype.
