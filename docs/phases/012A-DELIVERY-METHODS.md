# 012A - delivery configuration and exact quote groundwork
 
This stage builds delivery settings in Admin > Orders > روش‌ها و هزینه ارسال. It does **not** create orders, fulfill an order, change cart/reservation behavior, activate payment, contact carriers, or publish shipping prices to customers.
 
## Configuring actual methods
The database starts with zero methods and zero coverage rows; no fictional rates or destinations.
- **Fixed fee:** enter an actual agreed fee in whole toman; stored once in exact integer rial. A fee of zero requires an explicit confirmation, not an empty field.
- **Pickup:** only explicit zero plus confirmation, and actual pickup instructions/location must exist before enabling.
- **Manual quote:** no numeric fee; needs genuine shipping quote before an online payable amount exists. It is not free shipping.
- Choose actual coverage: explicitly nationwide OR enter one known province and optional city per line (province | city). Leaving coverage empty is permitted for a disabled draft only. A city-less line covers the named province, not every province. Unknown or invalid destination fields fail closed even with a nationwide method. Persian/Arabic letter and spacing variations are normalized; no official geographical verification or carrier API is inferred from free-text addresses.
- Disabled methods remain saved and are not eligible. Coverage, rate, instructions or other edits advance the method rowversion. Duplicate names/overlapping coverage and stale edits are rejected.
- Admin-only preview uses the same server quote arithmetic for a hypothetical province, city, and goods amount entered by the administrator. It does not have a saved customer address or create an order and cannot be used as checkout authorization.
 
## Integration contract for future real checkout
`DeliveryQuoteService.ResolveOwnedAddressAsync(customerId,addressId,methodId,goodsIrr,ct)` returns one of:
- `DeliveryPayableQuote(Identity, FeeIrr, PayableIrr)` – exact known fee and checked goods + fee (not a guarantee that a payment provider accepts that amount; provider caps still enforced).
- `DeliveryManualQuote(Identity)` – eligible manual estimate; no fee or payable amount.
- `DeliveryUnavailable(Reason)` – disabled, unsupported/foreign/inactive or invalid address, unknown coverage, invalid configuration, invalid amount or arithmetic overflow.
 
Identity includes actual method ID/title/kind, revision, normalized province/city, actual owned address ID/revision, goods IRR, instructions, quote and expiry time. It is **not** a signed checkout token or frozen order snapshot. The future checkout must bind the identity to the current cart generation, re-resolve under the existing order/address transaction plus `DeliveryMethodService.LockAsync`, compare revision and exact amount, and freeze a separate delivery fee/payable snapshot. Keep existing Order.TotalIrr merchandise-only. A genuine payment attempt must always match the exact frozen goods + delivery amount and validated provider cap, never undercharge or treat manual/unknown as free. Actual fulfillment remains a separate verified-payment-gated stage. There are no checkout or payment route changes in 012A.
 
## Safe migration
`20270101050000_AddDeliveryMethods` follows the complete 15-migration payment foundation; new tables only, no seeds. Use the reviewed Windows LocalDB wrapper:
 
```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain012Delivery.ps1
```
 
It accepts the exact approved chain from 009Social (11), 12, 13, 15, or existing 16. Default is backup/restored-copy rehearsal only; after approved success, repeat with `-ApplyToMain`. Existing customer names/consent/reviews and settings remain unchanged; no payment evidence is invented. If payment attempts/evidence already exist, the foundation guard refuses this automatic upgrade and a separate reviewed migration is required. No server migration or deployment is included.
 
Verification runs real admin HTTP/CSRF/revision/coverage tests, owned-address quote arithmetic/ownership/overflow and no order/payment/reservation mutation in disposable SQL, browser admin desktop/mobile, unchanged customer rehearsal checkout, payment foundation regression, Windows two-path migration and package checks.
