# Reviewed backup and disposable restore verification (015A)

These Windows Maintenance scripts back up the **explicit local SQL database** and only durable media references present in that backup. They do not deploy, migrate, activate payment/SMS, restore over the running database, export application secrets, or delete retained backups. The SQL backup itself contains customer/order data and is private.

## Provisioning (administrator, once)

- Put the tracked maintenance scripts in an administrator-owned protected code directory. Select an existing **private local backup directory** on the SQL host, outside the app/repository/public web root, releases and DataProtection keyring, and disjoint from the persistent media directory. Both roots must be on ready fixed local drives; mapped network/removable/root paths are rejected. Reserve space for the backup, media and a separate temporary full restore. A preflight checks twice the allocated source database size plus conservative headroom; the actual restore file sizes from FILELISTONLY and copied-media lengths are checked again before each operation.
- Grant only the authorized Windows backup principal, the local SQL Server service identity as needed for backup/restore file I/O, administrators and SYSTEM access. Do not grant Everyone, Authenticated Users, Users, Guest, anonymous or other broad groups read/write rights. The scripts reject broad content-access grants, reparse paths, overlapping or unsafe roots, and loose/default database names. Administrators remain responsible for reviewing any custom ACL groups and ensuring the root is not shared or web-served.
- SQL uses **Windows Integrated Authentication**, no password or connection string stored in the bundle. SQL instance must be explicitly local (e.g. ".", "localhost", ".\SQLEXPRESS") and SERVERPROPERTY MachineName must identify this machine. Production database is exactly KhatoonEquipmentDb. The script uses encrypted local SQL transport with the local-server trust boundary; it does not change ASP.NET Core TLS configuration or trust a remote server. SQL principal must be authorized to BACKUP the selected database and RESTORE/CHECKDB/drop its uniquely named disposable verification copy.
- The script does not copy DPAPI keys, payment/SMS secrets, user secrets, IIS configuration, certificates or app configuration. Keep any necessary protected infrastructure/key recovery plan separately under appropriate access controls, not in this portable bundle.
- Only a deliberately constrained CI path with CI=true and KHATOON_INTEGRATION_TEST=disposable-ci may run the fixture test harness. The backup/verify scripts permit -AllowDisposableFixture only for: exact (localdb)\MSSQLLocalDB, KhatoonEquipmentDb_BackupCI_<6-32 alphanumeric> and dedicated KhatoonBackupCI_<id> paths underneath the Windows temporary directory. Never use fixture mode on the production database.

## Actual backup

From the reviewed maintenance directory:

    powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Backup-KhatoonStore.ps1 -SqlInstance '.\SQLEXPRESS' -Database 'KhatoonEquipmentDb' -BackupRoot 'D:\KhatoonPrivateBackups' -MediaRoot 'D:\KhatoonMedia'

Replace instance and directory examples with the real local explicit SQL and private storage paths. For a manual pre-release backup, optionally pass -ReleaseCommit followed by the exact 40-character lowercase commit SHA of the release for association. This is a label, not a substitute for compatibility verification; scheduled backups do not use a fixed release label.

By default both scripts require the complete 24-migration chain. For a separately reviewed pre-migration backup of an existing predecessor, explicitly supply `-ExpectedCurrentMigration '20261231174500_AddStoreSocialLinks'` (example: exact 11-migration predecessor). Only exact IDs at reviewed boundaries 11, 12, 13, 15, 16, 17, 18, 19, 20, 21, 22, 23 and 24 are allowed; unknown and transitional 14 are refused. Pass the same explicit ID to independent verification. This does not upgrade the source and does not satisfy the final release guard: after a separately reviewed migration, make a fresh default (24-chain) backup and verify it independently before release. Never infer the expected boundary from untrusted manifest contents.

Each invocation uses a mutex scoped to the canonical private backup root. A concurrent backup/test is refused. It:

1. Validates the exact expected reviewed migration prefix on the live database and its restored backup (default 24; explicit reviewed predecessor only).
2. Creates a uniquely named partial staging directory and SQL full COPY_ONLY backup WITH CHECKSUM, and independently executes RESTORE VERIFYONLY WITH CHECKSUM.
3. Restores using MOVE to unique private data/log filenames in a uniquely named disposable database (no REPLACE); runs CHECKDB, reads the exact migration history and all actual durable image, derived thumbnails, uploaded branding/logo, video and poster references **from the restored database**, including inactive and archived records. Recognizes the single bundled default logo as a Git asset, not a portable media ref.
4. Copies only those strict immutable media references with locks and SHA-256 evidence. Missing, invalid, empty or conflicting files fail closed, rather than silently skipping archival data.
5. Drops only the uniquely created and file-ownership-verified temporary restore database, not the live database; leaves unexpected restore artifacts for inspection. Atomically promotes the staged directory and finally writes the completion marker.

A successful command emits the completed bundle path. A failure returns nonzero and does not create a verified marker for the attempted bundle. Keep incomplete staging/verification files private for operator inspection; there is no automated retention deletion.

## Bundle contract and status

A completed production bundle directory name is KhatoonEquipmentDb_yyyyMMddTHHmmssZ_<32 lowercase hex GUID>. Files:

- database.bak (full COPY_ONLY SQL backup)
- media/ and optional media/videos/ verified durable content only
- manifest.json: SchemaVersion 1, Status Verified, BackupUtc and VerifiedUtc as UTC ISO timestamps; Database, explicitly selected SqlInstance, actual SqlMachine and ServerIdentity; optional ReleaseCommit; ordered MigrationHistory; SqlBackup path/hash/length, MediaFiles array with relative Path, Reference, SHA256 and byte Length; Verification (VerifyOnly, Restore, CheckDb, MigrationHistory and MediaReferences all true).
- COMPLETE: a single uppercase SHA256 checksum of the exact manifest.json file, created only after the staged bundle has successfully promoted.

The private root has latest-backup-status.json (SchemaVersion 1; Status Running/Verified/Failed; AttemptUtc and nullable CompletedUtc; relative BundleName or null; generic Stage). It is redacted and does not include SQL errors, customer details, secrets or absolute media paths. Freshness monitoring must require both the status and the valid COMPLETE/manifest for the named bundle. Partial or markerless folders do not count as success. Hashes detect corruption or accidental changes, not malicious tampering by a principal with write access; protect the root and retain an independently secured/off-host copy according to a reviewed backup policy.

## Independent restore verification (safe disposable rehearsal)

    powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Test-KhatoonBackup.ps1 -SqlInstance '.\SQLEXPRESS' -Database 'KhatoonEquipmentDb' -BackupRoot 'D:\KhatoonPrivateBackups' -BundlePath 'D:\KhatoonPrivateBackups\KhatoonEquipmentDb_<timestamp>_<guid>'

This command checks exact files, private ACLs, completion/manifest checksum, actual local SQL identity, full backup hash and header, each durable media hash and length, and absence of extraneous payloads. It performs another new restore, CHECKDB, exact migration and media reference reconciliation, repeats evidence checks and cleans up only its own verified temporary database. It does not open or overwrite the live store database, modify the bundle or change live media/configuration. It uses the same root mutex and emits only a generic PASS or redacted stage failure.

For a real disaster recovery, do not rename a disposable verification database over the live store. A separately reviewed recovery plan must cover maintenance window, current data preservation, selected backup point, immutable media recovery and application/configuration/credential validation before reopening the site. No automatic restore-to-production is provided here.
