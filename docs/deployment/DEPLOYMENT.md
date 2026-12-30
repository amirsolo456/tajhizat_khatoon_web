# Deployment

## Development

Use SQL Server LocalDB `(localdb)\\MSSQLLocalDB` and database `KhatoonEquipmentDb`. The development connection is in `appsettings.Development.json` because it uses Windows Integrated Authentication and contains no password; user secrets are supported through the project `UserSecretsId` and should be used for environment-specific overrides.

The application applies this project's migrations only in Development and refuses a connected database that has no migration history. It seeds only demonstration catalog data. It does not automatically migrate production.

## Production options

Option A: review an idempotent SQL script generated from the committed EF migrations, execute it with a separate migration identity, then run the website with a least-privilege application identity.

Option B: restore a compatible SQL Server backup after checking source and destination versions. Do not transfer development demo data. Preserve `__EFMigrationsHistory`.

Production must supply the connection string through protected configuration, use trusted TLS certificates, HTTPS, private SQL Server networking, backups and tested restores. Do not use `sa` or `TrustServerCertificate=True` in production. DNS and publishing are intentionally out of scope.

The current workspace does not expose a shell/EF CLI execution tool, so migration application and SQL script generation require review and execution in Visual Studio/SSMS before production use.

## Stabilization release gates

- Complete [migration reconciliation](MIGRATION_SAFETY.md) on a database copy before adding migrations.
- Do not expose the site until the [stabilization checks](STABILIZATION_CHECKS.md) pass.
- The admin cookie requires HTTPS in production; the application enforces HTTPS/HSTS. If IIS or another proxy terminates TLS, configure forwarded headers for explicitly trusted proxies/networks and test redirect behavior. Never trust arbitrary forwarded headers.
- Indexing remains disabled by default even in Production. Only after approving real catalog content, selecting one HTTPS canonical origin and configuring redirects for the other domains, set `Storefront:CanonicalOrigin` and `Storefront:IndexingEnabled=true` through production configuration. Search, admin, login and error pages remain noindex. Sitemap and product structured data are a later SEO milestone.
- Demo seed is opt-in in Development configuration and always disabled in Production.
