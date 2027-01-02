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

## Explicit one-boundary 23 → 24 schema upgrade with quarantined Zibal reconciliation

The existing `Deploy-KhatoonIisRelease.ps1 -PreserveZibalReconciliation` remains
an **app-only, same-schema** guard. It deliberately refuses an incompatible
previous app, a stopped prior release, or an acknowledgement attempting to
override that same-schema rollback requirement. Do not edit release evidence or
restart a 23-migration binary on the 24-migration database to work around it.

`Deploy-KhatoonSchemaUpgrade24.ps1` is a distinct, explicit maintenance path
only for the reviewed 23 → 24 `AddMinimumOrderQuantity` migration and known healthy
prior production releases 971e18d3 / 6cf38122. Unknown live paths, changed
migration history, active new payment initiation, or missing prior release
evidence stop the operation. Review the exact successful full CI run and both
archive digests independently. Download the application-only and maintenance
artifacts to an administrator-owned local folder as `app.zip` and
`maintenance.zip`. Validate the maintenance archive digest before extracting
or executing any script. Validate all manifest members; the helper repeats
both archive/manifest and commit checks. No unreviewed archive or stale staging
may be reused. Run elevated Windows PowerShell 5.1 using explicit absolute paths.

First use without `-Apply`: the helper verifies existing healthy HTTPS/readiness,
protected settings and exact SQL predecessor; takes a verified backup and an
independent restored-copy check; restores a unique rehearsal copy and executes
only the exact reviewed SQL in that copy, using SQLCMD quoted identifier and
fail-on-error. It retains the private rehearsal evidence and compares all table
counts, durable media references, positive non-null minimum/default and CHECKDB.
This does not change the live IIS path or original database.

After the successful rehearsal, the owner must explicitly approve the schema
change and acknowledge that there is **no verified app-only rollback across this
schema boundary**. Re-run with `-Apply -AcknowledgeNoCompatibleRollback` and type
`MIGRATE-23-TO-24` at the confirmation *after* the new rehearsal completes. The
new application is staged and validated before the isolated site/pool stop.
Zero remaining workers, prior release evidence and protected configuration are
rechecked. A fresh stopped predecessor backup is independently restored, then
the exact 23→24 SQL is applied, history/row counts/media/defaults/CHECKDB verified,
and a separate fresh target-tagged 24-migration backup independently restored.
Only then is the verified candidate path switched, while stopped with zero
workers, followed by canonical HTTPS/readiness/admin checks and writing genuine
deployment evidence.

If SQL was attempted, a failure leaves the known site/pool stopped for owner
maintenance; no old binary restart, automatic database restore, fake evidence
or blind retry is attempted. Keep the protected predecessor and target backups
and separate diagnostic logs. The protected Zibal historical binding,
reconciliation and disabled initiation remain unchanged; provider/SMS activation,
DNS, TLS, indexing and changes to customer/order/payment data are outside this
operation. Reconciliation may be temporarily unavailable while the isolated
site is stopped. Resume it with the healthy target, not a bypass of the
same-schema rollback guard. Any restore or unusual recovery requires a separate
review and owner decision.

Parameters: `-ExpectedPhysicalPath` exact known live application path,
`-ArchivePath` and `-ExpectedArchiveSha256`, `-MaintenanceArchivePath` and
`-ExpectedMaintenanceSha256`, `-VerifiedCommit` full commit,
`-VerifiedCiRunId` independently verified successful run, `-ConfirmCiSucceeded`.
The explicit apply and no-compatible-rollback switches are additional, never
implied by backup/rehearsal.


## Zibal checkout readiness after a verified release

The project selects Zibal by default (both providers remain Disabled, and
all live gates default false in GitHub and published artifacts). The actual
reviewed production IIS app-pool environment variables override the
application defaults; never change the release archive, commit a merchant
credential, or put active settings in appsettings.Production.json. Older
genuine inactive releases used the Zarinpal selector: both inactive archive
selectors are accepted with the same fail-closed checks. Provider selection
alone does not enable checkout.

### Local checkout (no bank transaction)

Use the existing restored-copy migration procedure in MIGRATION_SAFETY.md,
then `scripts/Start-LocalRehearsal.ps1 -Database <exact reviewed rehearsal DB name>`.
The launcher scopes Development, isolated LocalDB, development OTP and
Orders__EnableRehearsal=true to its child process; it explicitly disables both
live payment gates and restores the calling environment on completion.
Sign in with the locally displayed OTP, confirm prices/stock, then select
**ادامه ثبت سفارش آزمایشی** in the cart. This is intentionally not a live
payment and the original local/production database is rejected by the launcher.
Normal VS startup with the primary local database remains nonpaying.

### Production activation (operator procedure, not automatic deployment)

1. Complete verified release/backup, real catalog price review, actual public
   delivery methods/fees, and owner OTP access. Preserve the existing protected
   merchant version, callback origin, signing key and reconciliation. Never
   print secrets or expose the price export on a public route.
2. With the exact deployed application and its protected production SQL
   connection supplied only to the local operator process, run
   `dotnet Store.dll --review-payment-prices` in the deployed app directory.
   Compare the policy JSON (IRR amounts, all products, tier ranges, delivery
   rules) with actual business records. The final APPROVED_PRICING_DIGEST line
   is the exact hash to approve independently; do not approve a mismatched or
   stale policy automatically. The CLI has no web route, migrations, transport,
   SMS or writes.
3. For the restricted pilot, preserve the existing keys/merchant and bind only
   the approved existing test product, customer and delivery method. Review
   exactly these IIS app-pool names and values (do not copy literal placeholders):
   * Payments__Provider=Zibal; Payments__Zarinpal__Mode=Disabled
   * Payments__Zibal__Mode=Live; Payments__Zibal__CallbackOrigin=https://ariadamkhatoon.com
   * Payments__Zibal__CurrentVersion=<existing verified merchant version>
   * Payments__Zibal__Merchants__<same version>__MerchantId=<protected existing merchant>
   * Payments__Integrity__SigningKey=<existing protected key>; Payments__Integrity__ApprovedPricingDigest=<independently approved exact digest>
   * Payments__ActivationConfirmed=true; Payments__CallbackLoggingReviewed=true
   * Payments__EnableReconciliation=true; Payments__PublicCheckoutApproved=false
   * Payments__Pilot__CustomerId / VariantId / DeliveryMethodId / ProductSlug = verified private fixture identities
   * Payments__EnableNewCheckout=true only after owner approves restricted live purchase.
   Save via the protected operator procedure, confirm no additional machine-level
   payment variables, and verify canonical HTTPS readiness after IIS reload.
4. Sign in as the one pilot customer, add only the exact private item, confirm
   quantity and amount, choose its private delivery, and complete one real
   merchant payment with the owner. Never claim payment from transport/HTTP
   reachability alone; verify actual callback, frozen amount, receipt, stock,
   ownership and reconciliation. Do not retry an uncertain payment blindly.
5. Approve public sale only after the actual test receipt succeeds, approved
   real prices/stock and delivery rules are available, and independent backup
   retention is established. Replace the pilot restrictions by removing the
   entire protected Payments__Pilot subtree and setting
   Payments__PublicCheckoutApproved=true in the same separately reviewed
   change. Exactly one of restricted pilot/public mode is required. If checkout
   must be closed, set Payments__EnableNewCheckout=false; preserve reconciliation,
   existing merchant version(s), key and audit history. Re-approve the price
   digest after legitimate pricing/delivery changes before new checkout.

A successful CI artifact is evidence of code readiness, not proof of actual
merchant activation. No deployment script in the release changes payment gates.
