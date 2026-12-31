# تجهیزات خاتون | Khatoon Equipment

Persian RTL livestock equipment storefront and administration portal. ASP.NET Core 10 Razor Pages, EF Core 10, SQL Server. Flutter files are retained for possible future API clients only.

## Development (Windows)

1. Install a supported stable .NET 10 SDK and SQL Server LocalDB if not already present.
2. Open `KhatoonEquipment.sln` or run from the repository root:

   ```powershell
   dotnet restore .\Store
   dotnet build .\Store
   dotnet run --project .\Store --launch-profile Store
   ```

3. For phase 006 acceptance, use the separate `KhatoonEquipmentDb_Rehearsal` database, following the [Persian rehearsal guide](docs/deployment/REHEARSAL_006.md). See [migration safety](docs/deployment/MIGRATION_SAFETY.md) before any schema change.
4. Configure admin bootstrap using [local secrets](docs/deployment/ADMIN_BOOTSTRAP.md), not committed passwords.
5. The launch profile uses HTTPS on localhost:22225. Demo seeding is disabled by default; enable it only against a disposable database. Do not sell placeholder listings or copy them to production.

## Design and verification

- [Architecture](docs/architecture/ARCHITECTURE.md)
- [Design system](docs/architecture/DESIGN_SYSTEM.md)
- [Deployment](docs/deployment/DEPLOYMENT.md)
- [First public deployment and release bundles (Persian)](docs/deployment/FIRST_PUBLIC_DEPLOYMENT.md)
- [Stabilization checks](docs/deployment/STABILIZATION_CHECKS.md)

Edit shared design tokens, then run `node design/generate.mjs` (do not hand-edit generated CSS).
