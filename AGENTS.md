# Khatoon Equipment | تجهیزات خاتون

Read [Architecture](docs/architecture/ARCHITECTURE.md) and [Design system](docs/architecture/DESIGN_SYSTEM.md) before changes. Keep both updated when decisions change.

- Preserve existing docs, Flutter sources and unrelated files. Obtain approval before installing software or publishing externally. Keep preview servers on loopback.
- The initial release uses stable ASP.NET Core 10, C#, Razor Pages for the public storefront and future customer/admin portals, an ASP.NET Core Web API, EF Core 10, and SQL Server.
- Keep a modular monolith with one authoritative ASP.NET Core backend. Future Flutter applications may consume the Web API, but Flutter is deferred and must not replace the current Razor Pages storefront.
- Development uses `(localdb)\\MSSQLLocalDB` and `ConnectionStrings:KhatoonEquipmentDb`; production secrets must use protected configuration. Never use EnsureCreated, drop databases, or auto-migrate production.
- Keep money in integer IRR. Display Toman in Persian. Use shared components for recurring UI, always bind cards to data and preserve the existing RTL design system.
- Keep sample data and placeholder media identifiable. Never simulate successful checkout or payment. Production auth, payments, database deployment and marketplace connections are outside this milestone.
- Build from Store with `dotnet build` when shell access is available. Verify real 404s, database-backed catalog reads, migration history, idempotent development seeding, RTL, keyboard access and mobile widths before release.
