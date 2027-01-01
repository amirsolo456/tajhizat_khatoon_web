# Production IIS staged release operations

These tools do not migrate or restore a production database. Use the separate
approved backup/rehearsal and migration procedure first. They support only the
reviewed isolated KhatoonStore app pool, a single local IIS site/root app, local
licensed SQL Server, ariadamkhatoon.com HTTPS, and existing persistent media and
Data Protection directories. Do not guess the actual site, SQL instance/service,
or current physical path. If protected configuration is stored in the old
release, mixed with conflicting machine/pool settings, or site-local overrides
would be lost, stop; no secret is copied from the old release. Public Kavenegar
must already be correctly configured outside the versioned app; the reviewed
payment gates must be false/unset, provider Disabled/unset, and merchant,
current-version and callback settings absent until explicit activation.
No OTP or gateway request is made by preflight or release.

## Verify the CI artifact independently

Select the exact approved GitHub Actions run and commit. Confirm all required
SQL/browser, Windows migration/reliability and win-x64 package jobs succeeded.
Download its win-x64 application-only ZIP, verify its SHA-256 against the
independently obtained artifact digest for that run (not merely a hash copied
from an untrusted ZIP), and retain the commit, run ID and digest securely.
The script checks the ZIP bytes, the embedded BUILD_COMMIT and exact sorted
MIGRATION_HISTORY marker, but does not contact GitHub or prove a human
attestation. The explicit -ConfirmCiSucceeded switch is the operator's
independent CI verification attestation. Never use an unrelated or re-zipped
archive under the original CI digest.

Run the separate backup and restore/rehearsal verification first with this
target release commit. The deploy guard requires a fresh completed bundle
(maximum age at most 24 hours), exact database and SQL identities, verified
restored-copy/CheckDB/migration/media results, completion marker, and rechecks
all manifest backup file hashes. It compares live SQL history to the reviewed
package exactly. A missing migration stops the release. A verified backup
never grants unattended permission to restore data.

## Read-only preflight (Windows PowerShell 5.1, elevated)

Supply existing verified values, not the examples or guessed defaults.
Use the approved package MIGRATION_HISTORY.txt for the explicit history file.
The preflight only reads configuration/metadata, SQL identity and migration
history, and, if already running, probes local HTTPS. It never writes settings,
changes service startup, authenticates to the storefront, sends OTP or pays.
It checks that IIS AlwaysRunning, root application preload and installed
Application Initialization module are already in place; missing warm-start
configuration gives a read-only warning and blocks Apply. Review and approve
any IIS feature/configuration installation separately; the scripts never set
these values. Until separately approved SEO activation, the read-only local
HTTPS probe requires both global robots exclusion and the home page noindex
meta tag; no HTML/robots contents are printed. Windows WAS, W3SVC and exact SQL service must run automatically.

    powershell.exe -NoProfile -File .\scripts\Test-KhatoonProductionPreflight.ps1 -SiteName '<actual IIS site>' -ExpectedPhysicalPath '<actual current path>' -MediaPath '<actual persistent catalog media directory>' -SqlInstance '<actual local SQL instance>' -SqlServiceName '<actual Windows SQL service>' -ExpectedHistoryPath '<approved extracted migration history marker>'

If SQL uses a locally reviewed self-signed SQL certificate, the optional
-TrustLocalSqlCertificate switch applies only to the **local** administrator SQL
connection, not the public HTTPS probes or app pool configuration. The helper
never relaxes TLS verification for ariadamkhatoon.com. HealthIp defaults to
127.0.0.1 and may be changed only to an IPv4 address assigned on this server.

## Stage and release

Run with the same site, expected existing path, persistent media and explicit
SQL inputs; default is strictly read-only dry run. Verify the output before
any maintenance approval. Replace placeholders privately, never in chat:

    powershell.exe -NoProfile -File .\scripts\Deploy-KhatoonIisRelease.ps1 -SiteName '<actual IIS site>' -ExpectedPhysicalPath '<actual current path>' -MediaPath '<actual persistent catalog media directory>' -SqlInstance '<actual local SQL instance>' -SqlServiceName '<actual Windows SQL service>' -ArchivePath '<downloaded CI win-x64 ZIP>' -ExpectedArchiveSha256 '<independent CI digest>' -VerifiedCommit '<exact 40-hex commit>' -VerifiedCiRunId '<verified numeric run ID>' -BackupBundlePath '<completed verified backup directory>' -ConfirmCiSucceeded

Only explicit -Apply plus confirmation authorizes staging/switching. If prior
app-only rollback evidence is unavailable/incompatible, a separate explicit
-AcknowledgeNoCompatibleRollback is required before staging. -WhatIf still
does not extract or mutate. The script creates an isolated versioned release
inside C:\Khatoon\Releases, never overwrites an existing version and never
copies customer data, media, persistent keys or old configuration. It fully
stops both the isolated site and app pool and requires IIS to report zero associated worker processes before switching only the root
virtual directory. It restores the original started/stopped state and checks
generic readiness, canonical HTTPS, exact global robots Disallow: / and anonymous home noindex, anonymous administrator guard and exact SQL
history when both were previously running. If originally stopped, runtime
health is deferred and no verified-healthy marker is written.

Rollback is app-path-only and permitted only for a prior controlled release
whose local verified-health evidence, critical binary/configuration digests
and exact migration marker all agree with the unchanged live SQL history.
Otherwise the site/pool are kept stopped for maintenance if their paths can be
safely identified. If a third-party operator changed the IIS path concurrently
or stop cannot be verified, inspect immediately; do not assume recovery.
No backup restore, migration, key reset, DNS/TLS change, payment activation,
credential copying or OTP is performed. Retain all releases/backups for
independently authorized recovery. The disposable guard test rejects unreadable or outstanding worker evidence, but no provider, production IIS or real database
has been exercised by the disposable guard tests.

## Same-schema application release while reconciling an existing Zibal pilot

The default guard still requires inactive payment configuration. Only when
there is an already configured restricted Zibal pilot with existing live
payment evidence, the reviewed **reconciliation-only** release can explicitly
use `-PreserveZibalReconciliation` on both preflight and deploy. First disable
**new checkout only** in the existing protected IIS app-pool settings; let
IIS reload/drain the old initiation-enabled worker and independently confirm
canonical readiness. Keep reconciliation, all merchant versions, the integrity
key, and the previous release intact. Never disable reconciliation or reset a
key to satisfy the default inactive-payment guard.

This opt-in requires initiation false, reconciliation true, public checkout
false, current Zibal Live and other provider Disabled, the exact canonical
callback, reviewed callback/referrer logging, all explicit private pilot
bindings and a valid reviewed price digest/signing key. The only supported
shape is one current Zibal merchant version exactly matching all existing live
attempts; unknown settings, machine-level overrides, missing/mismatched
bindings and any still-created/requesting attempt are refused. No migration
or gateway call is triggered by the release script. Existing reconciliation
workers may continue their normal work outside the brief app-path shutdown.
No payment or signing configuration is written, copied, reset, echoed, or
stored in the release evidence. An in-memory fingerprint and existing live
attempt count are compared before shutdown, while stopped, immediately before
path changes, after startup and on the rollback path. A changed setting,
logging flag or attempt count blocks continuation rather than bypassing safety.

For this mode only, a restored-copy verified backup assigned to the exact
candidate commit is required within one hour and must postdate the latest
existing live payment attempt update. Current live application readiness and
verified compatible old-path evidence are mandatory; the
`-AcknowledgeNoCompatibleRollback` exception is forbidden. Verify the exact
old release against its genuine CI artifact/evidence; do not manufacture
local evidence. The target artifact must have the exact unchanged reviewed
schema and CI attestation. Dry-run first; use `-Apply` only after review as
above. Keep new checkout false after the app path is switched. Reopening a
restricted pilot is a separately reviewed action, not part of this script.
