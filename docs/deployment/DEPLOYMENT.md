# Deployment

## Development

Use SQL Server LocalDB `(localdb)\\MSSQLLocalDB` and database `KhatoonEquipmentDb`. The development connection is in `appsettings.Development.json` because it uses Windows Integrated Authentication and contains no password; user secrets are supported through the project `UserSecretsId` and should be used for environment-specific overrides.

The application applies this project's migrations only in Development and refuses a connected database that has no migration history. It seeds only demonstration catalog data. It does not automatically migrate production.

## Production options

Option A: review an idempotent SQL script generated from the committed EF migrations, execute it with a separate migration identity, then run the website with a least-privilege application identity.

Option B: restore a compatible SQL Server backup after checking source and destination versions. Do not transfer development demo data. Preserve `__EFMigrationsHistory`.

Production must supply the connection string through protected configuration, use trusted TLS certificates, HTTPS, private SQL Server networking, backups and tested restores. Do not use `sa` or `TrustServerCertificate=True` in production. DNS and publishing are intentionally out of scope.

The current workspace does not expose a shell/EF CLI execution tool, so migration application and SQL script generation require review and execution in Visual Studio/SSMS before production use.
