# Khatoon Equipment architecture

## Current slice

Store is one ASP.NET Core 10 modular-monolith host. Razor Pages provide the Persian RTL public storefront and are the planned foundation for customer and administration portals. Read-only Web API endpoints share the same application services and expose `/api/catalog` and `/api/catalog/{slug}` for future Flutter or other clients. The public routes remain `/`, `/products?q=`, `/category/{slug}` and `/product/{slug}`; `/components` is development-only.

`KhatoonDbContext` uses EF Core 10 and SQL Server. Catalog reads are scoped, asynchronous, no-tracking queries over published products, categories and sellable variants. `SampleCatalog` has been removed from the runtime path. Development seeding is idempotent and only runs in the Development environment.

The initial database modules are catalog, pricing and inventory: categories, brands, products, product-category links, variants, images, configurable attributes, specifications, price tiers, warehouses, balances and transactions. Prices are integer IRR (`BIGINT`) and are displayed as Toman. Inventory balances use SQL Server rowversion and non-negative quantity constraints.

Flutter files are preserved as deferred future applications. They must consume the canonical Web API rather than create a second source of truth.

## Module boundaries for subsequent phases

- Catalog owns stable product URLs, categories, brands, attributes, variants and unique SKU identifiers. Add paged query contracts and administration application services before catalog growth.
- Pricing selects tiered prices server-side. Persist amounts as checked integer IRR, including future order snapshots. Never trust browser prices.
- Inventory owns stock movements, reservations and concurrency control by SKU and warehouse. Future order workflows must revalidate prices and stock in a transaction.
- Identity owns phone OTP, SMS adapters and secure HttpOnly sessions. Require CSRF protection for cookie-authenticated changes, role-based admin permissions and audit logs.
- Integrations use independent Torob, Digikala and SnappShop adapters with retryable background jobs and a transactional outbox.
- Publishing validates versioned visual settings, builds immutable assets and switches a cached manifest atomically.

## Local verification

Use the installed stable .NET 10 SDK. Configure `ConnectionStrings:KhatoonEquipmentDb` through Development configuration or user secrets, then run `dotnet ef database update` only against the confirmed LocalDB development database. Review an idempotent script before SSMS execution. Do not migrate production automatically.

## Stabilization decisions

- Public list requests are bounded and paginated; the API keeps the existing JSON array shape and returns X-Total-Count and X-Page headers. Current display price is the lowest positive retail price of an active, unarchived variant; stock is for that variant, not a checkout guarantee. Exact variant selection, tiered pricing, stock reservation and uploads are separate next phases.
- Categories are read once per catalog service scope. Search supports category names and common Arabic/Persian letter variants. Full-text search and shared invalidation/caching are deferred until measurement.
- Admin creation is draft-only and requires a category, unique SKU/slug and a valid integer price. No unimplemented publish/edit link is offered. Existing published sample records are retained.
- First reconcile the handwritten migrations against a backed-up database copy; do not generate or apply a blind baseline against the current database.

## 006-A product administration

`CatalogAdminService` owns product creation, metadata editing, duplicate drafts and publication transitions. It uses dedicated input models, serializable transactions and the existing modified timestamp (stale-edit detection), verifies eligible categories and variants before publish, and never resets or migrates databases. The unique database indexes remain authoritative. Restoring/activating does not publish; existing product slugs remain immutable to preserve URL safety even for an unpublished former publication. Admin routes use existing Identity and antiforgery. Variant editing and media are separate following slices; public catalog filtering remains unchanged.

## 006-B metadata administration

`CatalogMetadataService` handles categories, brands, definitions, values and product specifications: scoped read models, server-side validation, hierarchy cycle prevention, stable category URLs, soft archive/restore and transactional mutations. `VariantAttributesService` handles existing variant assignments with one selectable value per definition, scoped ownership and existing timestamp conflict handling. Public detail reads include only active specifications; list reads do not load specifications. Safe category/brand media handling remains in 006-E.

## 006-C variants and pricing

`VariantAdminService` manages scoped variants without deleting stock/history. `PriceTierAdminService` uses serializable transactions for quantity/date overlap validation, and `PricingService` is the authoritative current-tier selection and exact integer IRR quote boundary. Existing variant/minimum unique index remains, so the same breakpoint is edited/restored rather than separately scheduled in parallel rows. Catalog detail reads include eligible variants and currently valid prices; list reads remain unchanged. Public GET quote and selection never reserve stock or create orders.

## 006-D inventory

`WarehouseAdminService` owns warehouse metadata/status. `InventoryQueryService` supplies bounded, no-tracking balance and ledger projections. `InventoryService.ApplyAsync` is the authoritative stock mutation boundary: transaction-scoped SQL Server application lock per variant/warehouse, serializable transaction, rowversion precondition, idempotent operation receipt in existing movement reference, checked quantity/reservation arithmetic, one ledger row per committed adjustment. All changes to tracked existing movement entities are rejected by the context; no edit/delete route exists. Production reservations and transfers are deferred. No migration or destructive operations.

## 006-E media

`MediaStorage` accepts only JPEG, PNG and WebP with matching signature, extension and successful single-frame decode. Bytes (10 MiB), dimensions (8192 each, 24 MP), concurrent native decodes (2), and gallery size (20) are bounded. Approved MIT SkiaSharp and Linux native assets are pinned to 4.151.2. The upload is re-encoded as WebP (1600px and 400px maximum edges, EXIF orientation applied, no original metadata); random names are created with CreateNew. Only validated reference names may be served, and the delivery endpoints additionally check active SQL references and catalog publication, or require administrator access for private previews. Storage is an absolute configurable `Media:StoragePath` outside the checkout/build/web root (default OS local application data); back up this directory and the SQL database together, and restrict filesystem writes to the app account. Removed/replaced/rejected-operation files remain inaccessible unless referenced by another record; offline reconciliation of orphan assets is deferred rather than deleting files during SQL transactions. No schema change.

## 006-E feedback: card and gallery separation

The existing ProductImages.IsFeatured flag designates the single dedicated card image; other photos are independent detail-gallery entries. No gallery photo is promoted automatically. The editor uses separate forms for both roles, links from product list/edit, and opens after saving a draft. The detail album has a keyboard-operable thumbnail selector loaded only on detail pages.

## 006-E video album extension

The additive migration `20261230181300_AddProductVideos` creates a separate ProductVideos table linked to Products, with immutable file/poster references, title, display order, dimensions, duration, size, audit/status and indexes. Existing ProductImages uses IsFeatured for a single dedicated card image; other photos are detail-only; no existing data is rewritten by the new migration. The ProductVideos service shares the product's revision and serializable transaction checks; removal archives metadata and hides delivery without deleting binary history. The authorized upload service invokes installed FFmpeg/FFprobe through argument-list processes (no shell), validates MP4/MOV container signature and probe, bounds input (60 MiB, 120s, 4K, 60fps), uses one conversion slot and timeouts, disables external media references, fully decodes/re-encodes to H.264/AAC MP4 (max 1080px edge, 30 fps), creates a PNG poster and removes staging files. No original bytes are retained. The public route checks published eligible product and live video references, enables HTTP ranges for seeking and never accepts arbitrary paths. Video metadata is included only by detail queries, not catalog lists. FFmpeg and ffprobe are external configured executables; no executable binary is bundled in Git. See docs/deployment/PRODUCT_VIDEO_SETUP.md.

## 006-F final verification and hardening

Public paged list reads now select a single eligible category, cheapest active variant, SQL aggregate stock, variant count and dedicated card media plus brand in a bounded projection. Detail retains split queries for full specifications, variants and bounded photos/videos. Product SEO metadata is read only on details. Create, variant and tier editors use the same exact decimal-to-integer IRR validation; currency arithmetic remains server-authoritative. Development demo seed is opt-in, not enabled by default. Admin requests require the existing role and antiforgery; dynamic HTML uses Razor encoding; protected pages are no-store with same-origin CSP, frame denial, nosniff and controlled error messages in all environments. New verification runs on isolated SQL and actual headless Chrome without adding app dependencies.


## Product editor workspace

The existing product-specific Razor Page routes and services stay authoritative, including role checks, antiforgery, revision checks, media limits, validation and POST redirects. The shared admin layout renders an identified product workspace and active section on direct requests; the admin-only enhancement fetches HTML for same-product tabs, linked pricing tiers and editor forms, validates the returned workspace, and replaces only the panel. POST requests preserve native form encodings and existing handler URLs, and are never automatically retried after a network failure. The original URLs and browser history remain available for refresh, back/forward and no-script access. Public pages load no product-editor script. No schema, catalog, pricing or media business-rule changes.

## 007 customer phone authentication

Customer records are separate from Identity administrator users. `CustomerPhoneAuth` serializes per-phone OTP state/registration in SQL, persists keyed digests rather than plaintext, enforces expiry, retry and resend limits, and uses a separate customer cookie/policy. The encrypted short-lived challenge cookie binds login to its requesting browser. The opt-in Development sender writes generated OTPs only to a local temp file; default and production paths fail closed until the real provider is explicitly implemented. No real OTP is returned in web responses. Additive migration creates Customers and CustomerOtps without modifying existing catalog/admin tables. See docs/phases/007-CUSTOMER-PHONE-AUTH.md.

## 008-A shopping cart (approved owner model)

`Carts` has exactly one owner: a `Customers` FK or a SHA-256 digest of a random protected guest-cookie token, with fixed 30-day guest expiry and an active/merged/expired status. Filtered unique indexes prevent multiple active carts per owner. `CartItems` uses `(CartId, ProductVariantId)` as its composite primary key and a positive integer quantity constraint. Customer carts persist across login/logout. On verified OTP, guest and customer owner locks are acquired in lexical order in one SQL transaction; quantities combine by exact variant, and the guest source is marked merged only after destination changes commit. No stale guest token can reopen that source. Over-stock/unavailable merged lines remain visible and marked for correction; representational limits defer merge without deleting the guest cookie or data. Add/increase validates published product, active category, active variant, price and available stock via `InventoryService.AvailabilityAsync`; decrease/remove remains possible when stock or publication changes. Mutating cart paths are scoped exclusively to the authenticated customer or the protected guest cookie and require antiforgery. Guest visits issue no SQL cart until an eligible add. The header counts units, not lines; price display uses the authoritative existing PricingService and current data, never a browser-supplied amount. No inventory balance, reservation, movement, order, address, checkout or payment write is performed. Migration `20261230203500_AddShoppingCart` adds only the two approved tables, constraints and indexes. See `docs/phases/008-CART-ORDERS.md`.

## Home visual redesign
The homepage reads only existing ICatalog methods and the existing cart header count. No model, migration, business service, route or database writes are introduced. Index sets a view-data presentation flag consumed by the shared storefront layout/card/header/footer; the home-only script enhances existing links, native search and carousel controls. No script is loaded on other routes and the visual assets are local. Existing curated-collection work on the separate visual-cleanup branch is not merged because it includes an unapproved migration. Reviews/newsletter/sales ranking await actual data infrastructure.

## 008-B cart quote
PricingService owns checked per-line and aggregate integer IRR calculations for current eligible retail/tier pricing. Real retail vs effective tier delta is separated into discount and premium. Any unpriced or overflowing line invalidates the aggregate, and insufficient stock/pending merge prevents a final amount. CartPriceReview protects a browser-local comparison digest tied to the server-owned cart; the time-limited acknowledgement token is a separate purpose and POST re-reads current data with antiforgery. No persisted quote, order authorization, inventory change or schema change; a future checkout must transactionally revalidate.

## Cart and live quote presentation
CartGlass and the shared ProductImage presentation model are Razor/CSS-only. Product quantity uses an optional small HTML quote fragment on the existing product route, calculated with the same server PricingService and rendered using the same UI partial; no new API, pricing rules, database changes or checkout routes. Native forms remain the fallback.

## Customer auth presentation
Login and Verify retain the existing OTP handlers and customer cookies. Verify reads only the current protected challenge timing state for display of the existing cooldown/hour window; read failure omits the timer without changing verification. The timer never sends a code or authorizes a request. No auth, rate-limiting or database model changes.

## Approved glass reference refinement
The homepage reveal wrapper extends the active existing decorative banner through the featured section, then restores the solid olive surface. Native links, media projections and PriceDisplay remain server-rendered; the featured product price uses the identical catalog DTO as its normal card. Local category-only fallback art does not override administrator-uploaded category media and cannot supply product photography. No data, catalog selection, pricing, review data, inventory, order or authentication changes.

Storefront skeleton loading is purely a non-blocking browser presentation enhancement. Native GET links and forms continue navigation; no POST, customer session, server handler, data or price behavior changes. Media waits for actual load/error and quote states remain authoritative.

The `HomeBannerSlide` presentation list owns decorative, versioned long scene assets and existing native banner links. Only the active image is requested initially; a later selection decodes its image before overlay fading. All product photography still resolves from catalog database media references. No database or business changes.

## 008-C customer address ownership

The additive CustomerAddresses entity links directly to the authenticated Customers row, with bounded address text, normalized recipient phone and ASCII postal code, timestamps and SQL rowversion. CustomerAddressService alone performs mutations using per-customer transaction-owned application locks and owner-scoped reads. The filtered unique default index, two-step default reassignment inside the transaction, deterministic fallback on default deletion, and compare-before-write revision maintain address consistency. The protected Razor Page derives the customer ID from the dedicated claim, never from input; all cross-account IDs return 404, guest/admin cookies do not authorize access, and responses are private/no-store. Address changes do not change the login phone or create orders; future orders store their own immutable delivery snapshot. The safe upgrade helper targets migration seven without rewriting existing tables.

## 008-D transactional order rehearsal

Orders, OrderItems, OrderReservations and OrderSettings are additive, immutable commercial snapshots with separate current product/address records. OrderService wraps current cart and price-review checks, signed per-customer attempt identity, address revision, configured duration, allocation and cart clearing in one serializable transaction. Order creation is denied unless Development, explicit opt-in and exact isolated database naming/server allowlist; original/production never creates rehearsal orders. OrderSettingsService uses singleton CAS and an order transaction lock; global 30-minute default can be changed by an authenticated administrator, applying only to future reservations. InventoryService remains the stock write boundary and uses existing exact variant/warehouse transaction locks; reserve updates reserved units only, cancellation/expiry releases them, and internal verified test consumption updates both quantities and immutable ledger. The worker periodically recovers expired holds after restart. Lifecycle transitions serialize on the same lock, deny cross-owner access, reject invalid/late/duplicate payment references and use no payment endpoint. Future production payment implementation requires a genuinely verified provider and explicit separate enabling. Order management E/F and real financial integrations remain separate.

## 008-E admin orders and truthful append-only audit

OrderAdminService provides bounded no-tracking projections for administrator-only list, search and filter, and consistent order/allocations/history read under the existing order lock. Administrator cancellation derives identity from the authenticated administrator principal, validates rowversion and reason, and calls the existing lifecycle transaction. No generic status setter, payment, stock edit or shipping mutation. OrderStatusHistory is additive with relational transition/actor constraints, transactional append on actual state transitions and application-level immutable history. Existing orders receive a single current-state observation at migration time with a distinct LegacySnapshot actor and no fabricated original actor or timing. Initial creation, customer/admin cancellation, expiration and internal verified-test consumption each record the corresponding true actor, status change and reason. Expiry triggered by a late request remains recorded as a system event. Rehearsal gating, ownership and inventory locking from D are unchanged.

## 008-F owner-scoped order history

CustomerOrderService projects bounded lists and receipt/history scoped exclusively to the active authenticated customer. Rehearsal rows are excluded outside allowlisted Development test databases independently of the placement feature flag. The detail uses the existing reservation lock for a consistent status/events read. Public timeline projects only previous/next status, generic actor type and UTC recording time; it does not transmit admin identifiers, internal reasons or provider references. Cancel uses the existing lifecycle transaction, antiforgery, owner and test gate; the confirmation GET is read-only. Countdown does not alter status or inventory. No DB migration or real payment/fulfillment. Local rehearsal launcher sets temporary process configuration for the existing Development OTP sender and checkout, isolated named restore/temporary code log/test media, loopback and separate Chrome profile. Main, production and saved secrets unchanged; no authentication bypass or new provider.

## Store branding (008 visual extension)
Migration 20261231132000_AddStoreBranding adds one StoreBranding singleton (id=1), a relative LogoReference, audit timestamp/administrator and SQL rowversion. The only initial row points to the owner-supplied bundled default. StoreBrandingService reads once per request; the common LogoImage partial uses the current thumbnail from the existing persistent MediaStorage, with the bundled logo if absent or invalid. AdminOnly multipart POST and antiforgery, existing bounded single-image validation/re-encoding and rowversion guard prevent arbitrary paths, unsafe files and stale overwrites. Old files are not deleted; unreferenced logo/media paths are not served. No changes to product, order, pricing or identity tables. Backup/restore includes both uploaded logo and its derivative when referenced.

## 008-G checkout generation and stock consistency
OrderCheckoutToken v2 binds a digest of the already-rendered commercial identity and exact cart rowversion (existing schema), in addition to price, quantity, customer, operation GUID and reservation duration. CartService explicitly touches the parent row on every write, including committed order clearing. Replayed committed operation IDs return the prior receipt; an uncommitted old token cannot place an identical rebuilt cart. The browser quote-review digest retains its original price-review semantics. Inventory writes use one common reservation application lock followed by sorted pair locks, prevalidate allocations before mutation and fail closed if aggregate held order rows exceed a balance's reservation; extra legacy reserved units are preserved. Failed order/lifecycle transactions detach tracked state. No schema, auth provider, real payment or shipping changes. The test allowlist matches the exact launcher naming pattern and refuses lookalike databases.

## Official storefront trust seal
The footer links to the HTTPS eNAMAD verification endpoint with the owner-issued public identifier and logo code. The required origin referrer is explicit on the link and image. Only cart/customer CSP image sources additionally permit `https://trustseal.enamad.ir`; admin/account restrictions and the script, style, frame and form policies remain unchanged. No external script, secret or database migration is introduced.

## 017 payment amount integrity (under development)
Production checkout requires a separately reviewed price/delivery policy digest outside SQL.
Database price changes are not automatically trusted; check the same serializable transaction
that reads cart pricing. The additional immutable order and receipt seals and server-side
least-privilege deployment are release gates, not optional substitutes. See
[phase 017](../phases/017-PAYMENT-INTEGRITY.md).

## Tiered-price discovery

The homepage may show up to six real published products with a currently reachable
lower tier unit price. This is deliberately not a catalog category row, new price
policy, marketing promotion or synthetic inventory record. A separate no-tracking
catalog read scans current-tier, in-stock candidates in ordered, 32-product
batches. For each product it uses the same effective tier and default-unit price
selection as the quote service, and picks the lowest default-price variant among
the qualifying variants. It links directly to that variant. A qualifying price
must actually apply at a larger order quantity within sellable stock and have a
representable integer IRR total; an uncovered retail gap, equal/higher unit price,
expired, future, inactive, archived or unbuyable tier is not a discount
advertisement. The derived final range uses existing pricing rules and is never
stored. A purely server-side discovery marker is not serialized into the existing
catalog API. The normal catalogue query, checkout, frozen orders and payment
policy are unchanged. The product quote fragment also renders the explanation
from the currently selected variant, not from stale client-side prices.

## 014 gated search discovery

StorefrontSitemap projects the same published non-pilot products as EfCatalog, categories with at least one public product, and the fixed attested public-information links. It produces bounded UTF-8 XML on the configured canonical HTTPS origin only when the existing Production indexing gate is intentionally enabled; disabled route returns 404/noindex and robots retains the exact global exclusion. No price, identity, request host/query, unpublished data, or fake lastmod is exposed. Empty categories and listing plus search results are noindex; private/API/price-fragment responses explicitly carry noindex. No production settings, schema, payment, or publication changes. See [014 operational and draft content](../phases/014-SEO-TRUST-MARKETPLACES.md).
## 032 stock purchase receipts (isolated migration 25; not yet released)

One administrator-scoped invoice records actual supplier, optional reference, purchase date, immutable line display snapshots and integer IRR unit costs. Every line connects uniquely to one existing positive physical inventory movement. The SQL Server posting procedure revalidates administrator role, bounds and resolves each pair, takes the existing order lock then sorted pair locks, checks expected rowversions and holds, and commits balance increments, header, lines and movements together. Exact operation-ID replay returns the receipt; a changed commercial input never overwrites it. EF exposes read-only receipt entities (tracked writes are blocked); the admin Razor page invokes the procedure with a typed table-valued parameter. No customer-facing costs, stock reductions, payment, fulfillment, historical backfill or supplier settlement. Corrections and accounting require separately audited future documents. The schema25 deployment/backup guard and combined release still require review; no downgrade may erase receipt evidence.

Migration 25 creates the dedicated SQL role `KhatoonStockReceiptPosters` without adding any account. It grants the receipt procedure and table-type permissions and denies direct insert/update/delete on the receipt tables, even for the existing application's db_datawriter membership. Production cutover must explicitly verify the exact existing database principal is not dbo/sysadmin/owner and then add only that principal to this role; never replace app credentials or grant db_owner. The isolated HTTP integration test uses the synthetic least-privileged principal and verifies role permissions independently.
