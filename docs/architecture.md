# Khatoon Equipment architecture

The initial release is an ASP.NET Core 10 modular monolith. Razor Pages serve the Persian RTL storefront and future customer/admin portals; `/api/catalog` is the stable ASP.NET Core Web API boundary for future Flutter or other clients. EF Core 10 and SQL Server are the authoritative catalog, pricing, and inventory store.

The initial schema contains categories, brands, products, variants, images, configurable attributes, specifications, price tiers, warehouses, inventory balances, and inventory transactions. Inventory balances use SQL Server `rowversion` and check constraints. Prices are integer IRR and are converted to Toman only for display.

Future identity/OTP, cart, orders, payments, reservations, shipping, audit, SEO, and appearance-snapshot modules should be added behind application services and contracts; they are intentionally not implemented in this phase.

The public storefront reads published records from `KhatoonDbContext`, not fallback mock data. Development seeding is enabled only in the Development environment and never overwrites existing slugs. Flutter sources remain preserved but deferred.
