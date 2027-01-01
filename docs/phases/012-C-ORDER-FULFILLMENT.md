# 012-C — evidence-based order fulfillment

This phase records only actual fulfillment actions, separate from financial state.
Payment initiation/reconciliation remain disabled by default; no gateway, SMS,
carrier API, refund, simulated public payment or fabricated tracking is introduced.
Only the admin's explicitly confirmed action can create an append-only event.

Eligibility is recomputed in the existing order lock from the exact non-rehearsal
Paid order, immutable approved delivery/payable snapshot, live ReceiptVerified and
Applied attempt, amount and provider reference match, merchant binding, positive
verification claim and evidence time, matching VerifiedGateway history and fully
Consumed reservations whose variants/quantities and completion dates match the order.
Any inconsistency, expired/unpaid/review/reversed/legacy/rehearsal order is blocked.
Shipping: Packing → Dispatched (actual carrier and tracking required) → Delivered.
Pickup: Packing → ReadyForPickup → Collected; no carrier/tracking. Admin records
each event only after it happened; the terminal event is immutable. No amount,
inventory, payment reference, financial order status or payment history is changed.
A per-operation GUID, exact preceding event revision, unique order/sequence and
order/state, predecessor FK plus serializable existing order lock prevent concurrent,
duplicate or stale changes. Exact replay is idempotent; another payload is refused.
The buyer's private receipt displays only their actual steps, dates and tracking,
not internal admin IDs, operation IDs, payment authority or merchant identity.
Tracking is safe plain text, never an HTML snippet or auto-generated tracking URL.

## Local upgrade

New additive empty 21st migration: `20270101120000_AddOrderFulfillmentEvents`.
Never downgrade if an actual fulfillment event exists (migration refuses).
Use reviewed source and stop Visual Studio/debugging. First run **local rehearsal only**:
```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain012Fulfillment.ps1
```
Only after inspecting the fresh restored copy and separate explicit approval run
the same script with `-ApplyToMain` on local original. It requires the exact known
history prefix (11–21 except partially applied 14), preserves all prior data and
requires no existing real payment, delivery snapshot, inquiry or fulfillment rows;
if evidence exists, stop for a separate migration review, never erase evidence.
Do not run this local-only wrapper against a server or production database.
No launch/deployment/gateway activation is approved by this migration.

Tests are disposable SQL/HTTP; fixture tracking and synthetic receipt never
enter the actual Store or live database. Full migration matrix tests combined 11→21
and separate 20→21; dedicated real LocalDB tests use the already verified fake-handler
coordinator, including pickup and exact financial/stock invariants. Persistent session
harness tests actual Store Razor admin and owner HTTP routes on loopback with isolated
keys/database and test-only receipt; no SMS, provider or external carrier calls.
