# Payment integrity hardening (in progress; do not activate live payments)
The checkout already rejects browser-supplied payment amounts, binds the protected
checkout token to the authenticated customer and exact cart/price/delivery revision,
uses checked integer IRR, and verifies Zibal's server response against the
frozen amount and unique receipt. However, the existing independent comparisons
all ultimately read the same SQL database. Consistent unauthorized writes can
change both product pricing and the corresponding frozen/verified rows.
Do not enable real payments until every tier of the following boundary has
passed its dedicated tests and reviewed production preflight.

1. Independently approve the complete pricing and delivery policy outside the SQL
   database. The operator-only `Store.exe --review-payment-prices` command
   exports current price and delivery data without changing the database or
   contacting a payment provider. Review actual SKUs, unit/tier prices (IRR),
   quantities/date bounds, shipping fees and coverage against approved business
   records before placing the exact reviewed digest in protected environment
   configuration `Payments__Integrity__ApprovedPricingDigest`. Never simply
   regenerate it automatically from the potentially compromised database.
   A change to business pricing or delivery rules requires review and reapproval;
   normal shopping/browsing, inventory/stock changes, and already-approved frozen
   orders must not depend on the *current* pricing digest.
2. Authenticate immutable order snapshot fields (customer, order identity,
   exact items and quantities, unit/total amounts, delivery fee and payable)
   using a versioned key held outside SQL. Verify it before initiation, callback
   verification, application and receipt/fulfillment. Do not silently bless
   legacy/unsealed rows. Add a separate durable authenticated provider receipt
   that can only be created from a matching direct provider verification (not
   from the database, callback, or an admin-entered reference). Any invalid or
   absent evidence blocks payment/fulfillment and is logged safely for review.
3. Production access must use a separate least-privilege app SQL identity with
   no schema/role administration, no externally reachable SQL port, restricted
   protected keys, audit/independent backup and recovery. A fully compromised
   web server or trusted administrator/key cannot be defended by a DB signature
   alone. Protect the server and privileged access separately. Validate in a
   disposable database using injected inconsistent and coordinated changes.
   Never test attacks or send real provider requests against the live shop.

This branch is not approved to activate production payment until all three
areas have verifiable implementation and operational setup, including key
rotation/recovery and legitimate admin price edits. This phase keeps payment off.

## Implemented code (review and integration tests required)
- Current approved pricing digest is checked with fixed-time comparison inside
  the serializable order transaction. Existing orders are not repriced.
- Approved snapshots are authenticated with HMAC-SHA256 using the separately
  provisioned `Payments__Integrity__SigningKey` (32 cryptographically random
  bytes, base64). Up to three prior version keys can verify historic evidence;
  keep keys and backup securely separate from database credentials. Do not lose
  or silently replace a key. Legacy unsigned live orders must go to review.
- Migration 23 adds nullable request and receipt integrity MACs, with no row
  rewrite or simulated evidence. Provider authority is sealed after actual
  request-response and verified receipt only after exact direct verification.
  Unsealed/mismatched evidence never authorizes redirect, automatic paid
  application, or shipment; forged paid rows are presented as needing review.
- Use `scripts/Upgrade-LocalMain017Integrity.ps1` for restored-copy rehearsal
  then separately explicit local apply. Actual SQL release requires correct
  history, backup, restored-copy tests, outage approval and fresh target backup.
- Before a controlled real purchase, add explicit protected test account/variant
  restrictions and prepare a clearly identified 1,000 Toman (10,000 IRR)
  test SKU with three units. Never seed the public catalog with a fake test
  product or enable public checkout for an unreviewed merchant/configuration.

## Restricted owner connectivity test
The live initiation gates now require exactly one of a configured restricted pilot or
`Payments__PublicCheckoutApproved=true`. Keep public approval off during the pilot.
The reserved `khatoon-payment-test-` slug namespace is excluded from all public
product lists, related/search results and reviews; the exact product detail and
cart access require the configured authenticated customer. The reserved delivery
method is pilot-only. Test paid orders must not enter real shipment fulfillment.

After the signed version is installed and verified on a **payment-disabled** server,
the authorized local SQL operator can run
`Store.exe --prepare-payment-pilot <customer-id> <admin-id> <existing-category-id>`
only against the reviewed server database (or explicitly named restored LocalDB
rehearsal). It inserts one private SKU, dedicated stock of 3, 10,000 IRR unit
price and zero-fee test pickup, prints the resulting identifiers, and refuses a
second active fixture. Use the actual owner's verified customer identity; never
use a guessed ID or change a real customer's data. Confirm the running application
already hides the reserved namespace before creating the product. Review the
new price policy (including the test SKU) and protect the exact digest/key
separately. Set the four pilot bindings (CustomerId, VariantId, ProductSlug,
DeliveryMethodId) under `Payments__Pilot__` configuration. No real bank call is
made by provisioning. The owner performs the first small real transaction with
separate consent after merchant/egress validation. Disable initiation first,
then archive fixture and pickup after existing transactions are fully reconciled,
before separate approval for public payment.
