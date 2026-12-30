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

## Homepage merchandising

The homepage has three manually curated collections (best sellers, discounted products and best value). The HomepageProductPlacements join table stores group, product ID and explicit display order, with uniqueness and range constraints; it does not change product prices or infer sales/discounts. AdminOnly Razor Pages manage each collection; the write validates publication state and duplicate selections and replaces one collection in a transaction. The storefront reads all placements in a single no-tracking query and maps them to the existing catalog DTOs, excluding inactive/unpublished products. Empty sections are visible only in Development. Apply migration 202612300001_AddHomepageProductPlacements first in a confirmed test database; do not auto-migrate production.
