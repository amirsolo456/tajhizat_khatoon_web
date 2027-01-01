# Product-level minimum order quantity

One product-level minimum applies independently to each variant line in the cart.
The default is one. This is not a wholesale tier: existing variant-specific tier
thresholds and retail prices determine the unit amount only for valid quantities.
The admin edit and create fields use the same validated product form, and copies
inherit the minimum. Existing legacy POST clients omitting the new property
preserve an existing minimum; they receive 1 for a new product.

No client value authorizes the minimum. The catalog quote/API rejects a
below-minimum quantity, defaults omitted quantity to the DB minimum, and shows
insufficient stock without lying about the available units. Add, Set, Increase
and Decrease must result in either an allowed nonzero quantity or removal.
A stale or merged cart below a changed minimum retains the exact selected units
but requires correction; aggregate payment is unavailable until corrected.
The server re-reads the rule at serializable checkout and again before new stock
allocation. The price-review fingerprint includes the minimum. Existing frozen
orders are grandfathered: later changes cannot invalidate receipt seals, release
or consume old holds incorrectly, or alter the frozen amount.

Schema 24 adds one nonnullable positive integer to Products, default 1, with
no business-row rewrites beyond the default column. Rehearse restore and exact
23→24 migration and separately approve production apply before release. See
docs/deployment/MIGRATION_SAFETY.md. Protected ApprovedPricePolicy v2 includes
the new field: new live orders require independently approved digest, not a
database/admin request derived approval. Existing payment activation boundaries
and test-pilot cap stay unchanged.
