# Phase 008: Cart and orders

Branch: `feature/cart-orders-008`, based on the owner-approved 007 (including minimalist cards and safe LocalDB upgrade). No merge into master, production deployment, or migration of the actual original database is authorized by implementation approval. Each subsequent subphase waits for owner acceptance.

## 008-A: approved cart model and rules

- `Carts(Id bigint PK, CustomerId nullable FK Customers, GuestTokenHash varchar(64) nullable, Status tinyint, CreatedUtc, ModifiedUtc, ExpiresUtc nullable, RowVersion rowversion)`: exactly one owner, one active cart per owner via filtered unique indexes; guest expires 30 days from token issuance, customer cart persists. Guest token is cryptographically random, protected, HttpOnly, SameSite=Lax, Secure on HTTPS/production, with SHA-256 digest only in SQL.
- `CartItems(CartId bigint FK Carts, ProductVariantId bigint FK ProductVariants, Quantity int, CreatedUtc, ModifiedUtc)`: composite PK `(CartId, ProductVariantId)`, positive quantity. Maximum 100 distinct variant lines; quantities are checked int, no arbitrary truncation.
- Read/update/remove exclusively through owner context; no posted customer/cart ID trusted. Serial per-owner SQL locks and unique keys prevent duplicate active rows. GET renders without creating SQL rows or altering stock.
- Add/increase checks published and active product/category/variant, current positive price, and available stock in eligible warehouses. Decrease/remove allowed for stale lines. Selected SKU is preserved. Unit price uses PricingService at current quantity; full quote/discount/price-change acceptance is 008-B.
- Successful OTP redirects home as 007. Guest cart merged once into customer's active cart; equal variants sum, distinct variants retained. Over-stock/unavailable lines remain with warnings and can be reduced/removed; merges exceeding schema/application limits are deferred with guest retained and retry on cart page. Customer logout never exposes customer cart to other guest sessions.
- No change to physical or reserved inventory, ledger, catalog, order tables, real SMS or payment. No address or order models in A. The cart has no checkout CTA yet.

## Local rehearsal (after owner approval of this migration)

The current actual original database is already phase 007. Do not copy test records into it or enable automatic existing-database migration. The dedicated `scripts/Upgrade-LocalMain008.ps1` helper defaults to a fresh restored-copy rehearsal; `-ApplyToMain` explicitly opts into in-place promotion after the backup, migration, row-count, empty-new-table, media and database-integrity checks pass. Stop debugging; back up the original and restore a **separate** named test copy, or use the existing approved `KhatoonEquipmentDb_Rehearsal` if suitable. From the repository root, run one PowerShell command at a time:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:ConnectionStrings__KhatoonEquipmentDb = 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;TrustServerCertificate=True'
dotnet ef migrations list --project .\Store --startup-project .\Store
dotnet ef migrations script --idempotent --project .\Store --startup-project .\Store --output Khatoon008Reviewed.sql
```

Only after approval to apply it on the restored test copy:

```powershell
dotnet ef database update 20261230203500_AddShoppingCart --project .\Store --startup-project .\Store --connection 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;TrustServerCertificate=True'
```

Expect six migrations and two new tables. The existing original remains unchanged. To test, set Development and the test media directory; use the temporary development OTP provider only with synthetic phones as documented in 007, not on live customers. Confirm header count, add selected variant, increase/decrease/update/remove, persistence after browser restart and login, distinct browser/customer carts, stock limits and merge warning. Only after explicit further approval apply the additive migration to original DB, following fresh backup/restore verification.

## Next steps, outside 008-A

008-B definitive quantity pricing/discount/quote and price-change handling; 008-C multiple addresses; 008-D order snapshots, reservation/release/deduction, idempotency and transactional checks after reservation policy approval; 008-E admin orders; 008-F customer orders; 008-G full end-to-end hardening. 009 real SMS and payment setup. No subsequent stage begins without owner approval.

## 008-B: server-authoritative totals and quote review

The existing PricingService chooses the current active quantity tier at the exact cart-line quantity and one UTC read time. Cart lines show retail unit price when genuinely discounted, selected unit price, line amount and actual quantity discount, or a separately labelled price increase when the configured tier exceeds retail. CartAmounts uses checked integer IRR multiplication/addition and the shared Persian Toman renderer. Summary shows ordinary retail sum, discount, any tier premium, and final merchandise total (shipping not yet configured). A nonrepresentable/unpriced line invalidates the aggregate; over-stock or pending merge may show a clearly provisional amount but never the final payable value.

A small encrypted, time-limited, HttpOnly, SameSite cookie scoped to /cart records this browser's first viewed/last acknowledged cart fingerprint. It contains only the owned cart identity and digest of sorted exact variant ids, quantities, retail/selected price and review state. Changed quantities/prices require an explicit review of the new snapshot; a separate 15-minute protected form token and antiforgery POST recompute the current owned cart and reject stale/forged/cross-cart tokens. First view sets a comparison baseline only, not order acceptance. No database state, price lock, order authorization, reservation or checkout is created. Future 008-D must independently re-read and validate exact acknowledged prices and stock in its transaction; the browser baseline is not an authoritative order record. Clearing cookies/new browser simply starts a newly displayed quote.

No database changes, migrations, fake discount/coupon, tax, shipping, order, checkout or payment. The existing main-branch publishing direction supersedes the earlier branch-only note; verified commits are fast-forwarded without overwriting other work. Each functional stage remains subject to explicit local acceptance before proceeding.

## 008-C: approved customer address book

Migration `20261231113000_AddCustomerAddresses` adds only CustomerAddresses: owner FK to Customers (no cascade), title (80), recipient full name (200), normalized Iranian mobile (13), province/city (100 each), delivery street address (500), optional plaque and unit (30), ASCII ten-digit postal code, default flag, UTC timestamps and rowversion. A filtered unique index enforces at most one default, and the owner index supports scoped lists. The first saved address is automatically default; changing default clears the previous flag before setting the new one within the same SQL transaction. Deleting the default promotes the oldest remaining ID; deleting the last leaves no default. Thirty addresses per customer, validated and trimmed, Persian/Arabic digits normalized. Only the authenticated active customer may read or mutate their own addresses. GET edit/delete confirmation is read-only, writes use antiforgery and compare rowversion; stale edits fail without overwriting newer values. Posted customer/default identifiers cannot change ownership. All writes serialize with a transaction-owned per-customer SQL application lock. No shipping, order, stock, price or payment changes.

The account has a real address-book link. The new route uses shared header/footer and responsive RTL glass list/editor, native forms and explicit deletion confirmation. Province and city are text inputs; no fictitious postal/municipal validation or geocoding. The saved delivery number is not an authentication number; it need not be the same as the verified account mobile.

Run `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain008C.ps1` after pulling the approved master and stopping Store/VS. This makes a new backup and fresh migrated rehearsal copy; seven migrations expected. The helper also accepts a 007 original and performs the intervening additive 008-A migration on the copy, checking the old row counts and empty new tables. After local confirmation, explicitly use the same command with `-ApplyToMain` to apply the verified migrations in place after a fresh backup and restore, never copy test data over the original. Other phases still stop at their own target migrations.
