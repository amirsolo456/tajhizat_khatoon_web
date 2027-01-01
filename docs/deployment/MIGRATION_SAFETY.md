# Existing database: migration reconciliation

The two handwritten migrations, 202603010001_InitialCatalog and
202603240001_AddAdminIdentity, are intentionally retained. Never change their
identifiers, erase migration history, use EnsureCreated, or drop the database.

The submitted schema inspection reported 22 tables (including migration history),
166 columns, and 21 foreign keys. The EF model has been aligned with the existing
column types, sizes, nullability, identity generation, defaults and FK names and
delete actions. The new generated-model snapshot represents the reconciled
schema; the new migration creates only 15 missing non-unique indexes and the
PriceTiers quantity check. Invalid existing quantity ranges cause the migration
to fail without silently modifying rows.

## Local verification and application

1. Stop Visual Studio debugging and other running Store instances.
2. In SSMS, back up KhatoonEquipmentDb. Restore to a new, distinctly named
   database (for example KhatoonEquipmentDb_Rehearsal). Do not overwrite the original.
3. In Developer PowerShell, from the repository root, confirm .NET 10 SDK and
   EF tooling 10.0.16 are available. If absent, install the matching dotnet-ef
   tool only with approval. Run these commands against the restored copy:

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = 'Production'
   $env:ConnectionStrings__KhatoonEquipmentDb = 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
   dotnet ef migrations list --project .\Store
   dotnet ef migrations has-pending-model-changes --project .\Store
   dotnet ef database update --project .\Store
   ```

   Review the migration source before update. Confirm the connection targets
   the rehearsal database, not the live one. The commands use Production
   design-time hosting to avoid the Development startup seeder/migrator;
   no production server is contacted. If using the Visual Studio Package
   Manager Console, with Store selected as default and startup project,
   use Get-Migration and Update-Database instead.
4. Run scripts/check-catalog-schema.sql against the rehearsal database.
   Expect the two previous migration entries and
   20261230124917_ReconcileCatalogSchema. Verify old product, category,
   variant, stock, price tier, admin and role data remains intact. Test the
   storefront and administrator login on the rehearsal database with demo
   seed disabled. A fresh empty database and an upgrade from the two legacy
   migrations are independently exercised in the disposable CI database.
5. Only after approval, backup and successful rehearsal, explicitly target
   KhatoonEquipmentDb and run database update. Remove temporary environment
   variables after use. Never apply this to an unrelated database.

Development startup will migrate a new database, but refuses pending migrations
on an existing database unless Database:ApplyPendingMigrations is explicitly
enabled. Prefer the explicit tooling command above, not a persistent opt-in.
Set Catalog:SeedDemoData=false before adding real products.
Production remains a reviewed migration/deployment operation; startup does not
automatically migrate or seed production.

## Phase 006 update

The later additive migration 20261230181300_AddProductVideos creates only the new video metadata table and indexes. The original two migrations and reconciliation migration are preserved. The currently approved rehearsal target is KhatoonEquipmentDb_Rehearsal; see [Persian rehearsal steps](REHEARSAL_006.md) before applying any pending migrations. The old three-entry expectation above describes the stabilization milestone; the current branch expects four entries after explicit rehearsal.

## Phase 007: Windows LocalDB promotion

The approved phase 007 branch has five migrations. Stop all running Store instances first. From the repository root in Windows PowerShell, run `powershell.exe -NoProfile -File .\scripts\Upgrade-LocalMain007.ps1` to back up the original local database, verify and restore the backup under a unique name, apply the migrations only to the copy and compare row counts, history and CHECKDB. The original database and local settings remain unchanged. Review output, including missing media. The retained backup and restored database are under `%LOCALAPPDATA%\KhatoonEquipment\UpgradeBackups`; do not delete them until acceptance.

After owner approval and successful rehearsal, `powershell.exe -NoProfile -File .\scripts\Upgrade-LocalMain007.ps1 -ApplyToMain` repeats that verification with a fresh backup and only then migrates the original **local** database in place, preserving records and copying only the original database's referenced media into `%LOCALAPPDATA%\KhatoonEquipment\CatalogMedia` without overwriting existing files. It refuses to proceed if expected references are missing or conflicting. It sets machine-local development user secrets for the main database/media path, with seed and automatic existing-database migration disabled. Close and reopen Visual Studio normally to avoid inherited rehearsal environment variables. Do not copy test customers/products into the original database. SMS remains disabled until verified provider integration. This helper is not a production deployment script.

## Phase 008-A additive cart migration

`20261230203500_AddShoppingCart` is a separate migration adding Carts and CartItems only. Six history entries are expected after explicit rehearsal; the 007 entry point still defaults to five migrations. The dedicated 008 entry point `powershell.exe -NoProfile -File .\scripts\Upgrade-LocalMain008.ps1` rehearses from the current original local database under a fresh unique name. After owner approval, `powershell.exe -NoProfile -File .\scripts\Upgrade-LocalMain008.ps1 -ApplyToMain` performs a fresh backup, restores and migrates a copy, verifies six history entries, old row counts, empty new cart tables, media references and CHECKDB, then applies the same additive migration in place. Stop the application first; no rehearsal DB replaces the original. Do not alter prior migration files/history or substitute a rehearsal DB for the original. See [008-A rehearsal](../phases/008-CART-ORDERS.md#local-rehearsal-after-owner-approval-of-this-migration). Original schema/data application requires owner approval after the restored-copy test.

## Phase 008-C additive customer addresses

`20261231113000_AddCustomerAddresses` creates one new table and its FK, checks and indexes only. Seven migration history entries are expected. From the stopped local application use `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain008C.ps1` to create a fresh backup and uniquely named migrated copy. The helper checks history, counts of all existing tables, empty new address table (and new cart tables if upgrading from 007), media references and CHECKDB. Only after restored-copy approval, add `-ApplyToMain` to the same entry point for fresh backup, rehearsal and original in-place migration. Do not copy rehearsal addresses or other test data into the original. Previous 007/008-A entry points keep their exact targets.

## Phase 008-D additive orders, reservations and global settings

`20261231120000_AddOrderReservations` adds four tables only. Eight history entries expected. Stop the application and execute `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain008D.ps1` to create a fresh backup and unique migrated rehearsal; check history, original row counts, empty new tables, referenced media and CHECKDB. Only after approving the copy execute the same command with `-ApplyToMain`. Existing 007, 008-A and 008-C helpers retain their exact target. Default 30-minute setting works without inserting a row during migration. The checkout flag is false by default and the original/production database is always ineligible for test order creation. Never promote rehearsal orders, addresses or test stock modifications to the original.

## Phase 008-E additive order history

`20261231123500_AddOrderStatusHistory` creates one new table; nine migrations expected. The migration records one legacy observation of the current status for every pre-existing order (zero if there were none), without rewriting orders. Use stopped Store/VS and `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain008E.ps1` for fresh restored-copy rehearsal. The helper validates history, previous row counts, exact legacy baseline, media references and CHECKDB. Then, only upon approval, add `-ApplyToMain` to re-backup, re-rehearse and apply in place. Earlier helpers retain their exact targets. The original database remains ineligible for test order creation.

### Store branding (additive, tenth migration)
The `20261231132000_AddStoreBranding` migration creates only the singleton branding table and inserts its truthful default local relative logo path. Stop Store/VS debugging. From the repository root, run `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain008Branding.ps1` to back up and rehearse a fresh named copy. Verify migration history, existing row counts, CHECKDB and the singleton row; upload a logo only on the named rehearsal database when testing. Only after approval run the same command with `-ApplyToMain` (which repeats backup/restore and validates the original). The persistent media audit and the isolated rehearsal launcher now include uploaded branding image and thumbnail references; the bundled default is a Git asset, not a file in the mutable catalog media directory. Never restore a test copy over the original database.


## 010-C customer display name (after 009Social)

Use the explicit local-only wrapper `scripts/Upgrade-LocalMain010DisplayName.ps1` without `-ApplyToMain` first. The restored copy must preserve all private customer fields and leave new display-name/consent/decision fields NULL for existing customers. Only after separate approval may the wrapper target original LOCALDB. See docs/phases/010-C-CUSTOMER-DISPLAY-NAME.md. Production/server migration remains a separate reviewed batch; never infer public consent from a private Name.

## 010-D genuine product reviews (after 009Social or 010DisplayName)

Use the explicit local-only `scripts/Upgrade-LocalMain010Reviews.ps1` first without `-ApplyToMain`. It accepts exact 11 (`009Social`) or exact 12 (`010DisplayName`) history, applying any missing additive display-name migration before the new review table on a uniquely named restored copy; exact 13 is also supported for verification. The helper validates all original row counts, preserves private customer data and any existing display-name consent, leaves newly added display-name and consent fields NULL when upgrading from 11, and verifies that the new review table is empty, with trusted constraints and CHECKDB. Only after separate approval may the same wrapper with `-ApplyToMain` repeat backup/rehearsal and apply in place to original LOCALDB. Production/server migration remains a separate reviewed batch.

## 011-B3a durable payment foundation (no gateway activation)
Fresh additive IDs `20270101030000_AddPaymentAttempts` and `20270101040000_AddPaymentApplicationEvidence` supersede the isolated, never deployed 20261231200000/210000 branch migrations. Rehearse locally with `scripts/Upgrade-LocalMain011PaymentFoundation.ps1` (no switch); exact 11–13 or already 15 history accepted, unexpected partial migration 14 or existing payment evidence stops for review. The helper validates prior review/identity fingerprint, original counts, empty PaymentAttempts, constraints, backup and CHECKDB. Only after separate approval apply locally using `-ApplyToMain`. Production/server migration and gateway activation remain separate; no live payment route or DI registration exists, and the original DB is not eligible for simulated payments.

## 012-A delivery-method configuration (after 009Social or reviewed payment foundation)

The additive `20270101050000_AddDeliveryMethods` migration creates empty `DeliveryMethods` and `DeliveryCoverages` tables only. It does not activate shipping, payment, checkout, or invent delivery methods/fees. Run `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain012Delivery.ps1` without `-ApplyToMain` first. Exact histories of 11 (`009Social`), 12, 13, 15 (complete payment foundation) or 16 migrations are accepted; incomplete payment history (14) or any other unexpected history is rejected. A reviewed fresh backup/restored-copy rehearsal validates existing counts, customer identity/consent, reviews, payment foundation constraints and evidence policy, delivery table constraints and empty baseline (or existing settings fingerprints), media references, and CHECKDB. Only after explicit approval may the same wrapper with `-ApplyToMain` re-backup/rehearse and apply in place to original LOCALDB. If real payment attempts or evidence already exist, this foundation-only local wrapper refuses to proceed; use a separately reviewed upgrade that preserves that evidence. Production and payment activation remain separate reviewed steps.

## 011-B3b1/B3b2 frozen payable and dormant review evidence
The additive `20270101060000_AddOrderDeliverySnapshots` and `20270101070000_AddLivePaymentReviewEvidence` preserve existing orders and delivery settings, add an empty immutable payable and review audit foundation, bound verify claims and extend the order-history actor constraint. No real gateway or public payment endpoint is enabled. `scripts/Upgrade-LocalMain011Payable.ps1` targets 17 and `scripts/Upgrade-LocalMain011ReviewEvidence.ps1` targets 18, each defaulting to fresh backup/restored-copy rehearsal, never overwriting original. Only after separate approval apply locally. Foundation wrappers refuse any existing payment or frozen payable/audit evidence; do not clear evidence. The latest combined entry point below targets 19 and includes both prior additions.

## 013 public information pages

The additive `20270101100000_AddPublicInformationPages` migration creates an empty content table for the seven fixed information kinds (about, contact, shipping, returns, warranty, privacy, terms). It never publishes or invents legal terms, contact details, prices, warranty promises or delivery policy. Stop Store/VS debugging. From the repository root, run `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain013PublicInformation.ps1` without `-ApplyToMain` first. The exact histories 11 (`009Social`), 12, 13, 15, 16, 17, 18 (completed review-audit foundation) or 19 are accepted; incomplete payment history (14), unknown or earlier histories are rejected. The helper reuses reviewed backup/restore, old row counts, identity/consent/reviews/delivery fingerprints, trusted constraints and CHECKDB, checks empty initial public pages or preserves existing page data by fingerprint, and retains earlier fail-closed payment/payable/review evidence guards. If real payment attempts, frozen payable records or review audit events exist, a separate reviewed migration preserving those records is required; do not clear them. Only after explicit approval rerun with `-ApplyToMain` to back up, re-rehearse and apply in place to original LOCALDB. This is not a production deployment or policy approval.

## 011-B3b3b authenticated inquiry evidence (dormant)
Migration `20270101110000_AddPaymentInquiryEvidence` is the twentieth, with empty PaymentInquiryEvidence and PaymentReviewResolutions tables; no transaction, refund or payment activation. Use `scripts/Upgrade-LocalMain011InquiryEvidence.ps1` without switch for a fresh local backup/restored copy, exact reviewed history (11–20 except partial14/incompatible sibling), old data fingerprints and CHECKDB. Only after separate local approval repeat with `-ApplyToMain`. Existing payment, inquiry, resolution or frozen payable evidence is a blocker for this foundation-only helper; never delete it. Production activation and migration remain separately reviewed.


## 012-C fulfillment history (21 migrations)

`20270101120000_AddOrderFulfillmentEvents` is additive and empty; it is not
payment activation or shipment. For the reviewed local original, stop VS and run
`scripts/Upgrade-LocalMain012Fulfillment.ps1` first without apply to rehearse
on a fresh backup/restored copy; only after inspection and separate approval use
`-ApplyToMain`. Exact known 11–21 chain (14 partial is blocked), all previous
customer/consent/reviews/branding/delivery/public-page fingerprints and checks
retained. Real existing payment or fulfillment evidence requires separate review,
not removal or schema bypass. Downgrade refuses existing fulfillment rows.
Production deployment must use a separately authorized backup/restore/release
procedure; no new payment or SMS setting is enabled.

## Zibal mode 22
`20270101130000_AddZibalPaymentMode` only changes trusted payment mode/authority constraints; no prior evidence overwritten. Run `scripts/Upgrade-LocalMain016Zibal.ps1` for local rehearsal; explicit apply only after separate approval. No provider is activated by migration. Downgrade refuses existing mode 3 evidence.

### Payment receipt integrity (017)
`20270101140000_AddPaymentReceiptIntegrity` adds nullable authenticated request
and receipt MAC fields to existing payment attempts. No historic evidence is
backfilled or marked paid. Verify 11→23 or exact 22→23 using the reviewed
maintenance package; local restored-copy wrapper is
`scripts/Upgrade-LocalMain017Integrity.ps1`. Downgrade refuses existing MAC
evidence. The signing key and approved pricing digest must be independently
protected and backed up before payment activation.


### Product minimum order quantity — schema 24
`20270101150000_AddMinimumOrderQuantity` adds a nonnullable integer column to
`dbo.Products` with a SQL default of 1 and trusted positive-value check. It
does not modify existing order items, reservations, payment records, price tiers,
media, or customer data. A downgrade is refused when any non-default minimum
exists. Verify the independently restored 23→24 copy using the exact reviewed
maintenance SQL and manifest; 11→24 and 22→24 are also separately packaged
reviewed boundaries. `scripts/Upgrade-LocalMain022MinimumOrder.ps1` defaults to
a local fresh restored-copy rehearsal and verifies the unchanged product IDs and
minimum values after upgrading. Never run on production or apply automatically.

The protected pricing manifest is version 2 and includes each product's new
minimum. Old version-1 approvals intentionally fail closed for **new checkout**.
Before enabling new live checkout, independently review the exported exact
pricing policy, minimums and delivery rules and set the trusted approved digest
using the existing procedure. A manager changing a minimum must likewise
request independent approval. Do not copy a digest blindly from the database or
auto-approve it; the existing signed frozen order/receipt format and verification
of already-reserved orders remain unchanged.
