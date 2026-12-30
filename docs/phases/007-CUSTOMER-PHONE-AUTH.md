# Phase 007 — Customer phone authentication

Based on approved phase 006 commit `25c19f9` on a separate `feature/customer-auth-007` branch. The separate visual-design pull request is not merged or modified.

## Scope

- Public RTL login with Iranian mobile-number normalization (09…, +98…, 0098…, Persian/Arabic digits); registration automatically creates one customer account **only after successful OTP verification**.
- Six-digit cryptographically random OTP; five-minute expiry, 60-second cooldown, five sends per rolling hour, five wrong attempts per challenge, per-IP rate limiter. SQL stores only HMAC-SHA256 hex digest and state, challenge IDs and phone identifiers, not plaintext codes. The secret is a random base64 key of at least 32 bytes supplied out of Git. SQL transaction and per-phone application lock prevent concurrent duplicate accounts/challenges; unique phone constraints on both tables.
- Protected, expiring, HttpOnly challenge cookie binds verification to the browser. Customer session has a separate cookie authentication scheme and claim/policy; administrator Identity remains separate. Protected profile is scoped to the signed-in customer, supports safe name update, displays verified phone, and logout requires POST/antiforgery. Customer cannot become administrator or change their phone/account identity through form overposting.
- Header link points to customer area. Shared visual tokens and layout retained. Protected pages no-store, same-origin CSP, no framing, server-controlled authorization/validation.
- New additive migration `20261230190500_AddCustomerPhoneAuth` creates `Customers` and `CustomerOtps` only. No original table/database change, no deployment.
- SMS delivery adapter is intentionally development-only with explicit provider opt-in. No production provider, default key, fixed OTP, real SMS or external communication. Actual Kavenegar or another provider may be connected in the next SMS integration milestone after explicit configuration and approved credentials/template. Do not send API keys or real OTPs in chat.

## Safe development-only test

Pull the branch, use the existing isolated `KhatoonEquipmentDb_Rehearsal` (see [006 rehearsal guide](../deployment/REHEARSAL_006.md)). Generate and review idempotent migration SQL and explicitly apply only to that database. Expect five migration-history rows. Do not apply to original SQL database.

First receive this specific branch (do not switch back to 006):

```powershell
git fetch origin
git switch feature/customer-auth-007
git pull --ff-only origin feature/customer-auth-007
$cs = 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;TrustServerCertificate=True'
$env:ConnectionStrings__KhatoonEquipmentDb = $cs
$env:ASPNETCORE_ENVIRONMENT = 'Production'
dotnet ef migrations list --project .\Store --startup-project .\Store --connection $cs
dotnet ef migrations script --idempotent --project .\Store --startup-project .\Store --output Khatoon007Reviewed.sql
```

If `AddCustomerPhoneAuth` is Pending, inspect the SQL and back up the rehearsal DB first. Then apply the reviewed migration **only** to the named rehearsal database (stop the app first):

```powershell
dotnet ef database update --project .\Store --startup-project .\Store --connection 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;TrustServerCertificate=True'
```

Check in SSMS, read-only:

```sql
USE [KhatoonEquipmentDb_Rehearsal];
SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
SELECT OBJECT_ID('dbo.Customers') AS CustomersTable, OBJECT_ID('dbo.CustomerOtps') AS OtpTable;
```

PowerShell from project root, after backup and explicit migration on the restored copy (use a strong random temporary test key):

```powershell
$env:ConnectionStrings__KhatoonEquipmentDb = 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;TrustServerCertificate=True'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Catalog__SeedDemoData = 'false'
$env:Media__StoragePath = 'D:\KhatoonMedia_Rehearsal'
$env:CustomerAuth__Provider = 'Development'
$key = New-Object byte[] 32
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($key)
$rng.Dispose()
$env:CustomerAuth__OtpSecret = [Convert]::ToBase64String($key)
$env:CustomerAuth__DevelopmentOtpFile = Join-Path $env:TEMP 'KhatoonCustomerOtp.log'
dotnet run --project .\Store --launch-profile Store
```

Open https://localhost:22225/customer/login, enter a **synthetic test phone only**, then from another PowerShell read the last test code from the temp file:

```powershell
Get-Content (Join-Path $env:TEMP 'KhatoonCustomerOtp.log') -Tail 1
```

The development file is only written in Development, inside OS temp, with explicit provider opt-in. Never use real customer phone numbers in this mode. Delete the file after stopping the local test and clear temporary environment variables. Production fails closed until an actual provider is implemented/configured; development codes are never returned by the browser or a production API.

## Automated acceptance

CI uses disposable SQL Server with random secret/test phone data, creates a temporary local provider file and removes it on exit. Tests cover normalization, unauthenticated protection, CSRF, cooldown, expiry, failed attempts, single use, account reuse, profile ownership, admin/customer separation and logout. Previous phase regression and browser suites, EF model snapshot and legacy database fingerprint checks remain. No actual user database or SMS contacted.

Result: pending CI.

## Remaining limitations

No actual SMS can be sent until a real provider and verified template are configured in a future integration step. The opt-in local adapter uses synthetic phone numbers only. Customer addresses, order/cart, phone number changes and recovery, and administrative account lifecycle UI are future features. Expired OTP state is bounded to one row per normalized phone; an operational retention cleanup for inactive rows can be added before public rollout.
