# Phase 006 — Catalog administration

## Baseline

The approved baseline is branch `stabilization/core-005`. The current workspace inspection found the reconciled EF Core model snapshot and migrations, existing Identity, protected Admin Razor Pages, a draft product creation flow, and the shared Khatoon design tokens. No database reset or migration application was performed.

## Implemented in this slice

- Preserved the existing `PricingService` and `InventoryService` boundaries already present in the workspace.
- Added `Store/AdminComponentModels.cs` for dynamic administration control configuration.
- Added reusable Razor partials for admin buttons, text/number/price fields, textarea, select/searchable select, checkbox/radio/toggle, status badges, row actions, pagination, validation, notifications, empty state, modal/confirmation, image uploader and gallery.
- Extended the shared admin layout with Persian RTL navigation for attributes, pricing, warehouse and inventory history.
- Added responsive shared admin styles without editing generated `theme.css`.
- Added Persian status pages for workflows whose application services and mutation handlers are not yet implemented.
- Preserved the existing storefront, catalog schema, migrations, Identity, and generated theme assets.

## Service boundaries

- `EfCatalog`: public read-only catalog queries.
- `PricingService`: server-authoritative price conversion and tier selection.
- `InventoryService`: transactional balance and movement updates.
- `KhatoonDbContext`: persistence, constraints, and concurrency tokens.
- Shared Razor partials: presentation only; business rules remain in PageModels/services.

## Database and media

No schema change or migration was added in this slice. Existing media metadata remains in SQL Server and actual media storage/upload validation remains pending. No image-processing dependency was added. No `EnsureCreated`, database reset, drop, automatic migration or external publication was performed.

## Verification

The available Visual Studio workspace tools support code inspection and debugger execution but do not expose Git branch commands, SSMS row-count queries, or a disposable SQL Server test harness. Therefore branch creation, database mutation, migration application, automated tests, and upload verification are not claimed here. The new Razor partials should be build-verified before merge.

## Remaining work

- Product edit, duplicate, archive/restore, publish validation, multi-category and multi-variant editor.
- Category and brand CRUD.
- Dynamic attribute CRUD and variant attribute editing.
- Price-tier and warehouse/inventory Razor Pages and integration with the new navigation.
- Safe image storage, decoding, re-encoding and thumbnails.
- Integration tests against a disposable SQL Server database.
