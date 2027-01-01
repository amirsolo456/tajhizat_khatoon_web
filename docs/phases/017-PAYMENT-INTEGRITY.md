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
