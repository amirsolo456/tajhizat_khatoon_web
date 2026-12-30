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
