# Genuine product reviews (010D)
 
## Customer flow
- The existing product detail reviews tab shows only actual approved reviews for active published products. Guest customer must sign in; existing OTP/login flow is unchanged. An authenticated customer can write one review per product, rating 1-5, plain text 10-1000 characters, with explicit consent to publish the text and rating. No claim of verified purchase is made.
- The customer can access their review list from the shared account dropdown (including installed mobile web app), account page or profile navigation. Editing/resubmission clears homepage selection and returns to pending moderation. Withdrawal immediately removes the review from product and homepage, including if product becomes unavailable; no cooldown for withdrawal.
- Current consented display name is resolved dynamically via `CustomerDisplayNameRules.PublicAttribution`. Changing or revoking name consent changes attribution on subsequent reads; an approved text with its own separate public consent is otherwise attributed to «مشتری خاتون». Private Name, phone, owner ID and moderation reason never enter public projection. Obvious contact details/links and unsafe control characters are rejected; text is escaped by Razor, never interpreted as HTML. No seeded or synthetic public reviews.
 
## Administration
- Admin sidebar > نظرات محصولات. Filter status and search product/title/text. Pending reviews can be approved or rejected (reason required to reject); approved reviews can be hidden (reason required) or selected/unselected for homepage. Homepage includes up to three newest selected genuine approved reviews with links to their actual product.
- Product publish eligibility is shared with the existing catalog. Inactive customers and unpublished/archived/ineligible products never appear publicly. Moderation is POST/CSRF locked and optimistic revision checked. Admin sees consented label or generic label, not unnecessary private customer contact or name.
- One database row per customer/product; serializable application lock per customer and unique index prevent duplicate races. Server-enforced 60-second submission/edit cooldown and five new reviews per rolling 24 hours; separate bounded IP POST rate policy. Withdrawal skips mutation cooldown.
 
## Migration and local validation
Migration `20270101020000_AddProductReviews` follows display-name migration `20270101010000_AddCustomerDisplayName`. Additive empty table only; no review backfill and no change to products, customers, prices or orders. Existing migration guard remains enabled. The reviewed `010Reviews` wrapper accepts the exact 11-migration `009Social` history directly (it rehearses and applies both additive 12 and 13 migrations in order), the exact 12-migration display-name history, or the already-current 13-migration history. Any earlier or unexpected history is rejected. No public consent or reviews are backfilled.
 
After stopping Visual Studio/debugging, run the reviewed script from the repository root on Windows:
 
```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\Upgrade-LocalMain010Reviews.ps1
```
 
Only after reviewed backup/restored-copy checks pass, explicitly run with `-ApplyToMain`. The rehearsal launcher and CI verify the full exact migration chain, restored-copy row counts, preserved customer data and CHECKDB. Do not apply to production until a planned release, approved backup and verification.
 
Test coverage: disposal SQL, real development OTP for synthetic customers, ownership/CSRF/validation/rate/duplicate races, admin moderation and selection, dynamic name consent/withdrawal, product/account eligibility, actual browser desktop/mobile and standalone-mode review flows. Physical device install verification remains for final HTTPS release.
