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

## 006-A — Product administration (automated verification passed)

- The existing product creation route and DTO compatibility for a single category are preserved; the shared product editor also supports selecting multiple categories and an optional eligible brand, Persian/English names, descriptions and SEO metadata.
- `/admin/products/edit/{id}` edits metadata and category links with a timestamp stale-edit check. Every saved slug remains immutable because the existing schema has no historical publication flag. Existing variant data is preserved; variant editing follows in 006-C.
- `/admin/products` searches name, SKU and brand, paginates at 20, and filters status, category and available stock. Explicit authenticated, antiforgery-protected POST actions publish, unpublish, deactivate, activate, archive, restore and duplicate. Restore/activate always return an unpublished draft. No physical product deletion. Duplicate generates new slug/SKUs, copies descriptive data and variants, and deliberately does not copy stock, histories, tiers or shared image files.
- `CatalogAdminService` owns validation and mutation, using serializable SQL transactions, unique indexes, dedicated input fields, controlled error messages and existing timestamps. No migration or database configuration was changed.
- Canonical shared controls now render admin models with ModelState-aware HTML helpers; legacy public example/header/quantity branches are retained. The searchable selector uses admin-only JavaScript. Shared editor reused by Create/Edit.
- `checks/catalog-admin-006a.mjs` exercises the disposable SQL Server application through HTTP, covering creation, edit/stale edit, duplicate, status transitions, CSRF, filters and public route/API visibility. Existing CI is configured to run it on the feature branch.
- GitHub Actions run 52761591910 on commit `0018446` passed .NET build, EF snapshot reconciliation and deployment SQL generation, existing regression checks, design asset checks, the HTTP integration tests for 006-A on disposable SQL Server, and the isolated legacy database upgrade with preserved rows. Browser verification at desktop/mobile sizes remains pending before final acceptance; no deployment or original database change was performed. Remaining parts 006-B–F (brand/category/attribute CRUD, variants/pricing, inventory, validated images and final verification) are not claimed complete.

## 006-B — Metadata and configurable attributes

- `/admin/categories`, `/admin/brands`, `/admin/attributes` and `/admin/attributes/values?scopeId=…` are active admin workflows, with shared forms, server-side search/pagination, create/edit, explicit activation/deactivation and non-destructive archive/restore. Restore is inactive until explicit activation. Category slugs stay stable; parent relationships reject self/cycles, inactive ancestors and deactivation/archive of a parent with active children. Referenced categories and brands are never deleted.
- `/admin/products/specifications?scopeId=…` handles product-specific name/value/unit rows, with active specifications included in public product details only. `/admin/products/attributes?scopeId=…` assigns existing configurable attribute values to an existing variant; scoped ownership, one value per definition, uniqueness, eligibility and stale revision are checked on the server. Existing inactive value links are preserved unless removed. Full variant creation/editing and pricing remain 006-C.
- `CatalogMetadataService` and `VariantAttributesService` use dedicated inputs, serializable transactions and existing database constraints. No schema or migration change. Category images and brand logos are preserved; secure uploading is 006-E, not arbitrary URL input.
- `checks/catalog-admin-006b.mjs` verifies category hierarchy, unique slug, brand changes, scoped attributes and values, incompatible selection rejection, specifications, archive/restore and public visibility on disposable SQL Server. GitHub Actions run 52765265339 on commit `1f2fee8` passed the .NET build, EF snapshot check, original regression tests, 006-A/006-B HTTP integration on disposable SQL Server and the isolated legacy upgrade with unchanged rows. Manual UI remains to be confirmed; no migration is needed.

## 006-C — Variant and retail/wholesale pricing

- `/admin/products/variants?scopeId=…` creates and edits model/color/capacity/power/size/SKU and retail pricing, manages active/archive/restore, links the existing configurable attributes and tier editor, and shows read-only physical/reserved/available inventory by warehouse. Archived records and stock/history are never deleted; disabling the last sellable variant of an active published product or a reserved variant is rejected.
- `/admin/pricing` searches product/SKU; `/admin/pricing/tiers?variantId=…` creates/edits explicit inclusive quantity ranges, optional UTC validity, exact Toman-to-IRR conversion and status. Serializable mutation checks reject conflicting quantity AND time intervals, invalid dates/amounts/quantity and duplicate minimum. The existing unique variant/minimum index is retained without migration; a historical minimum is edited/restored rather than duplicated, including for different dates. This deliberate schema limit is visible in the UI.
- Product details render the selected variant, currently valid tiers and server-calculated per-unit and total price via GET; `/api/catalog/{slug}/quote?variantId=…&quantity=…` returns authoritative integer IRR (checked multiplication) and variant sellable quantity without exposing drafts/archived variants. Existing list DTO/card rendering is unchanged apart from optional detail fields; lists do not load tiers/attributes. No checkout or payment implemented.
- `checks/catalog-admin-006c.mjs` verifies exact pricing and dummy tiers 1/2/5/10, date and overlap rejection, duplicate SKU and invalid amounts, publication visibility, tier and variant transitions, and server quote. Existing regression and disposable upgraded-database checks are retained. GitHub Actions run 52769462060 on commit `65bfeae` passed .NET build, EF snapshot check, all existing regressions, 006-A/B/C integration on fresh disposable SQL Server, and the isolated legacy upgrade with unchanged rows. Manual UI review remains; no migration is needed.

## 006-D — Warehouses, balances and immutable movement history

- `/admin/inventory/warehouses` creates/edits warehouse names/codes and supports explicit active/inactive/archive/restore; stocked warehouses cannot be disabled or archived, and archived rows restore inactive. `/admin/inventory` is a paged searchable view of physical/reserved/available balance per SKU and warehouse, with availability and warehouse filters. `/admin/inventory/adjust` supports first receipt and existing balance intake, reduction and signed adjustment; a reason is mandatory. `/admin/inventory/movements` is a read-only paged ledger including reason, timestamp and operator.
- `InventoryService` serializes writes per variant/warehouse using a SQL Server transaction-scoped application lock plus serializable isolation and existing rowversion checks. It validates expected version, positive intake/reduction, nonzero signed adjustment, overflow and reserved-stock floor. First balance and movement are written in one transaction. Duplicate form operation GUIDs are stored in the existing movement reference along with operator and reason, and retries with the same pair/payload are no-ops; changed payload is rejected. No schema or migration change. Disabled/archived records cannot receive new stock; existing legacy stock can be reduced. `KhatoonDbContext` rejects changes or deletion of tracked existing inventory movement entities; no history mutation UI is exposed. SQL administrator access remains outside application enforcement.
- `checks/catalog-admin-006d.mjs` exercises the HTTP workflows, first balance, concurrent stale forms, concurrent duplicate receipt, invalid quantities/reason, archive protection and storefront quote. `InventorySqlChecks` uses exclusively the disposable SQL Server to set a reserved-stock fixture, then verifies rejection below reservation, atomic balance/movement, rowversion and immutable history. Prior regression and isolated upgrade checks remain. GitHub Actions run 52788572986 on commit `417e8c9` passed .NET build, EF snapshot check, all prior regressions, 006-A/B/C/D HTTP tests, direct SQL Server reserved stock, rowversion, atomic ledger and immutable history checks, and the isolated legacy upgrade with unchanged rows. Manual UI review remains; no migration is needed.

## 006-E — Validated media and storefront gallery

- After explicit approval, added SkiaSharp and SkiaSharp.NativeAssets.Linux.NoDependencies 4.151.2 (MIT) for Windows/Linux decoding and re-encoding. Uploaded JPEG, PNG and WebP files must have matching signatures and extension, successful complete decode, bounded file/pixel sizes and one frame. Images are orientation-corrected and re-encoded as optimized WebP, with a 1600px main image and 400px thumbnail. Original filenames/bytes are never stored. Random references, CreateNew and strict delivery routes prevent path traversal and collisions.
- Product edit links to `/admin/media/product/{id}`; category and brand list rows link to `/admin/media/category/{id}` and `/admin/media/brand/{id}`. Existing SQL media columns store references and alt/order/featured metadata; new images are limited to 20 per product. Editing, replacing, and removing from display use serializable transactions and parent revision checking. Removed assets are not physically deleted. Category/brand alt is represented by their existing visible names. Only current referenced public assets are served publicly; admin previews use a separate authorized endpoint. The original schema and migrations remain unchanged.
- Storage is outside source and build output, configurable via absolute `Media:StoragePath` (environment variable `Media__StoragePath`). Default is the OS account's local application data directory under KhatoonEquipment/CatalogMedia. On deployment choose a persistent absolute directory, grant app-account access, and back it up with SQL Server. Orphan assets after failed SQL updates or replacement/removal are not served; offline audit/cleanup is a future maintenance task.
- Storefront uses the central product card and shared media component, listing thumbnail only, lazy gallery thumbs, optimized detail image, names/alt, and category/brand logos with fallbacks. API shape changes are additive.
- `checks/catalog-admin-006e.mjs` uses only synthetic geometric fixtures and isolated SQL/storage. GitHub Actions run 52807892901 on commit `af86427` passed the .NET build, EF snapshot and SQL script, all previous regression and disposable SQL Server integration tests, the real JPEG/PNG/WebP media workflow (including a corrupt PNG with valid container signatures, 10 MiB limit, excessive side length, exact output sizes 1600×800 and 400×200, CSRF, metadata, publication and removal), and the isolated legacy database upgrade with unchanged rows. Manual UI verification remains; no migration is needed.

## 006-E feedback — Dedicated card photo, detail gallery, and video

- Card image and detail photos are separate, using the existing ProductImages.IsFeatured column; the card never appears in detail gallery and deleting it never promotes another photo. The management screen is linked from the product list, editor and post-create workflow. Gallery photos and video posters share one selectable stage on the detail page. Cards and catalog lists do not load videos.
- The owner approved FFmpeg/FFprobe for safe video processing (standalone host executables, not bundled). A dedicated ProductVideos table is added by migration 20261230181300_AddProductVideos; no existing table is changed by this migration. Video uploads are validated and converted to optimized MP4 with poster, stored outside Git with SQL metadata; title/order, replacement, archive, revision/ownership, draft/private delivery and range streaming are supported. See docs/deployment/PRODUCT_VIDEO_SETUP.md for explicit host configuration and safe migration rehearsal.
- Axios/SPA dependencies are not added; the existing Razor pages and a small detail-only script power the album. Upload controls, image cards and the rest of the design system are reused.
- Integration verification: commit `29d766d`, GitHub Actions run 52812665841 passed .NET build, EF snapshot and generated idempotent SQL, all existing regressions, real synthetic MP4/MOV upload/transcoding with audio/poster and range seeking, authorization, stale edit/replacement/archive, private draft visibility, client gallery selection harness, and isolated upgrade from the two legacy migrations with unchanged rows including ProductImages. Manual desktop/mobile visual review remains. No original database was changed. The dedicated card/gallery-only commit 43332cc passed CI run 52811122894.

## 006-F — Final acceptance and hardening

- Reusable administration table/filter/action tag helpers replace page-specific repeated wrappers. The shared validation summary shows all ModelState errors in Persian. The shared native confirmation dialog supports cancellation and explicit confirmation (including archive, unpublish and deactivation), while server authorization/validation remain mandatory. Mobile navigation allows the admin content to occupy the full viewport; table overflow is confined to labeled, keyboard-focusable regions.
- The storefront paged listing projects only the selected category, cheapest active variant, aggregate available stock, variant count, card image and brand; details load bounded album media and available variants/specifications. SEO title and description apply to the real detail HTML and are Razor-encoded. Create-price validation uses the same exact decimal-to-IRR boundary as variant and tier editors.
- Every admin endpoint continues to use Identity Administrator authorization and Razor antiforgery; authenticated users without the role, overposting, XSS encoding, CSRF, open redirect, logout and no-store/CSP headers are explicitly tested. Errors sent to clients are generic Persian messages even in development. Demo seeding is disabled by default; CI alone explicitly enables sample data in isolated DBs. No production connection, checkout or marketplace integration.
- The browser suite uses the runner's installed Chrome with Node's native WebSocket/CDP (no extra application/UI dependency), opens real authorized and public pages against the disposable SQL Server application at desktop and mobile widths, checks document overflow, RTL, font, labels, scroll regions, video playback/keyboard selection and confirmation cancel/accept. Artifacts include only the generated idempotent migration SQL and disposable browser screenshots. Verification result pending until the workflow finishes.
- The operator's separate SQL LocalDB rehearsal database is named KhatoonEquipmentDb_Rehearsal. See [the Persian rehearsal steps](../deployment/REHEARSAL_006.md) for precise safe commands and [video setup](../deployment/PRODUCT_VIDEO_SETUP.md) for FFmpeg/media configuration. The only necessary additive migration in 006 is ProductVideos; existing migration identifiers and existing tables are preserved. No migration to the user's database is claimed or authorized by this work.
