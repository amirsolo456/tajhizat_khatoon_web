# Local stabilization verification

Run against a backed-up **development** database. Do not point these commands at
production. The branch does not apply schema changes.

```powershell
dotnet --version
dotnet build .\Store
dotnet run --project .\checks\Store.Checks
dotnet list .\Store\Store.csproj package --vulnerable --include-transitive
node design/generate.mjs
git diff --exit-code -- Store/wwwroot/theme.css lib/design/theme.dart
git check-ignore -v .vs/test.tmp Microsoft/Windows/PowerShell/cache
```

Run the application with the Development profile and verify via HTTPS:

- Public home, products, search, category and detail pages; 404 for invalid slugs.
- A search for an existing SKU, Persian letters, Persian and Arabic digits, and category names.
- With more than 24 eligible products, verify next/previous and stable order; test `/api/catalog?pageSize=1` and the X-Total-Count/X-Page headers.
- Archived/inactive variants, hidden categories, and variants with no positive retail price must not leak into public display; a variant with no balance must show unavailable.
- Admin: guest GET /admin and /admin/products/create redirects to login; unauthenticated POST cannot create a product. A non-admin receives a 403/access-denied response. Successful local admin login, POST logout and reload from a private window. Bad credentials should fail; do not deliberately lock out your real admin.
- Admin: create a draft with valid category, SKU, price; missing category, duplicate SKU/slug, negative/too-large price must produce validation messages. Draft must not appear on the public store. The edit/publish workflow is deferred.
- Search/filter admin products and navigate pagination; dashboard includes variants with no balance in out-of-stock count.
- Forms and sidebar at mobile width; ensure keyboard access, RTL and no clipped controls.
- Development should show noindex, and robots.txt should disallow crawling. Do not enable indexing until release.
- Check the schema using [migration reconciliation](MIGRATION_SAFETY.md). Do not merge a generated migration that creates existing tables.
- Verify demo seeding is disabled before introducing real data, and existing development rows and admin accounts remain intact.

The dependency-free checks executable tests pure rules, not SQL or browser
integration. The existing `design/smoke.mjs` script is for a development database
with the nine demo products. Run it against a known HTTP dev port (or browser-trusted
HTTPS); it is not a production health check.

The initial CI restore reported vulnerable versions of Identity and PKCS. Packages
are pinned to the serviced .NET 10.0.16 release; verify the updated restore and
ensure the production ASP.NET Core/.NET runtime is also patched (10.0.16 or later
servicing version). Do not rely on package upgrades alone for the host runtime.
