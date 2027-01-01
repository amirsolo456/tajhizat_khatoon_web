# Reviewed schema25 upgrade (24 → 25; no automatic deployment)

Do not run this transition until the exact combined schema24 version is healthy and
independently attested on the server, and the exact schema25 commit passes **all**
CI, including disposable stock receipts, role verification, Windows and SQL/browser
tests. The schema24 branch, its historical helper, and deployed schema24 artifacts
stay unchanged. A schema25 migration requires separate explicit approval after a
restored-copy rehearsal.

## Reviewed artifact inputs

Use only CI artifacts with exact SHA-256 evidence from the successful run. Keep app
and maintenance archives immutable; verify full commit markers, artifact digests,
every maintenance file against SHA256SUMS, and obtain the exact independent
`MIGRATION_24_TO_25.sql` SHA-256 before invoking the reviewed helper. The existing
24-migration app's full commit/path and archive SHA-256 must agree with its
protected prior deployment evidence. Generic same-schema deployment is not the
migration entrypoint.

The new maintenance package contains `Deploy-KhatoonSchemaUpgrade25.ps1` and
`KhatoonSchemaUpgrade25.Common.ps1`. The helper first verifies local SQL identity,
IIS isolated worker settings, existing HTTPS/readiness, preserved disabled payment
initiation/reconciliation, and existing app-login mapping, then independently
backs up and restores a new uniquely named private database. It replays exact
24→25 SQL on that copy, compares existing table counts, media references and
minimum-order price policy, verifies expected empty stock receipt tables, schema,
constraints, triggers, role binding, and CHECKDB. The live source database remains
unchanged during the default rehearsal. No payment, SMS, remote service call,
DNS change, credential replacement, or automatic restore is part of this step.

The role is added only after migration and only to the existing exact enabled SQL
login and uniquely mapped database user derived from protected app-pool
configuration (including exact app-pool identity if integrated). The helper refuses
an owner or privilege outside review. It verifies effective login permissions by
impersonating the exact principal, checks it cannot directly write receipt tables,
and limits assignment to the dedicated receipt procedure/type role. No login is
created; never substitute administrator credentials, db_owner, group mapping or
server-wide grant if verification fails. A restored-copy role is confined to that
copy. Credentials are not printed.

## Invocation and recovery

From elevated Windows PowerShell 5.1 run the separately downloaded, hash-verified
script with explicit values:

```powershell
.\Deploy-KhatoonSchemaUpgrade25.ps1 `
  -ExpectedPhysicalPath 'C:\Khatoon\Releases\<exact-24-commit>\app' `
  -VerifiedPriorCommit '<exact-24-commit>' -ExpectedPriorArchiveSha256 '<64-hex>' `
  -ArchivePath '<reviewed-app.zip>' -ExpectedArchiveSha256 '<64-hex>' `
  -MaintenanceArchivePath '<reviewed-maintenance.zip>' -ExpectedMaintenanceSha256 '<64-hex>' `
  -ExpectedMigrationSha256 '<64-hex>' -VerifiedCommit '<exact-25-commit>' `
  -VerifiedCiRunId '<successful-run-id>' -ConfirmCiSucceeded
```

Without `-Apply`, this only rehearses the source backup on an independent copy. It
does not change IIS, original database or SQL app role. Never reuse the script's
stage files or bypass a refusal. For a separately approved maintenance window,
repeat exact verified inputs with `-Apply -AcknowledgeNoCompatibleRollback`, then
type `MIGRATE-24-TO-25` only after the rehearsal succeeds. Fresh stopped backup and
independent restore checks, exact zero-worker stopped boundary, original data and
policy checks, role assignment, target-tagged backup, app-path switch, and
HTTPS/readiness/admin guard verification are required.

After **any** SQL attempt do not start schema24 application against a schema25
database and do not auto-downgrade/restore; keep maintenance stopped on failure,
preserve both backups and private logs, and investigate. The schema25 migration's
Down refuses when any receipt/line/movement or app role binding exists.

Before live approval, review whether the scheduled verified backup points to a
stable tools directory with the old schema24 helper. Stage the new schema25 backup
scripts separately without changing the running schedule until cutover; after
successful migration replace the scheduled task's protected script set only with
the exact reviewed artifact and verify a real first scheduled backup/restore result.
Keep a verified off-host copy and preserve previous artifacts. Do not silently
disable or overwrite another task. If no task is registered, configure the reviewed
dedicated account using the existing registration procedure; do not embed a password.

The local-only path uses `Upgrade-LocalMain007.ps1 -TargetPhase 032StockReceipts`,
defaulting to restored-copy rehearsal. Keep local development data and production
data separate. No purchase costs are exposed to the storefront.
