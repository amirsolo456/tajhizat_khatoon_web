# تجهیزات خاتون · Design system

Use Persian, RTL, Vazirmatn and semantic HTML. The visual identity uses primary green for actions, dark green for headings, light green for illustrations, white surfaces and a soft grey background. Keep the layout lightweight and responsive. Premier1Supplies is a shopping and navigation reference only. Use original artwork and clearly label temporary product media.

## Generation

Edit design/tokens.json for colors, font, type sizes, spacing, radius, shadow parameters, mobile breakpoint and motion duration. Lengths use CSS pixels and Flutter logical pixels. Motion uses milliseconds. Edit design/store.css for component rules. Run `node design/generate.mjs` at root. Keep generated Store/wwwroot/theme.css and lib/design/theme.dart together. Never edit generated output directly. The generator substitutes BREAKPOINT for media queries. The storefront self-hosts Vazirmatn with OFL.txt. Register Vazirmatn as a Flutter font asset when wiring portal entry points.

## Components

Store/Pages/Shared owns one partial each for Header, Footer, Logo, Banner, CategoryCard, BrandCard, ProductGrid, ProductCard, PriceDisplay, Media, Icon, Button, TextField, NumberField, Dropdown, Checkbox, RadioButton, QuantitySelector and Modal. Use the shared layout and pass data through models. ProductGrid iterates products and delegates each to ProductCard. Only PriceDisplay converts IRR for Razor. The development showcase includes sample controls. Promote sample labels and options to model inputs when used by real forms.

Flutter portal code imports lib/design/widgets.dart for KhatoonSurface and KhatoonButton. Add each further reusable widget once here or in a shared design library as portal features arrive. Never copy page-specific product layouts. Bind each card to a product DTO and keep pricing decisions on the server.

Check wide and narrow RTL layouts, focus visibility, labels, keyboard navigation, reduced motion and readable Persian digits. Use meaningful alt text for real product photography. Decorative icons should remain hidden from assistive technology.

## Stabilization

Admin and login pages use the shared Button and PriceDisplay partials where applicable and admin brand colors consume the same generated theme variables. Pagination is a reusable partial. The administrator's full product editing workflow, reusable field/editor controls, and media library are the next design-system extension; sample field partials are not yet full input components.

## Admin component extension

The administration surface uses shared Razor partials in `Store/Pages/Shared` for fields, selectors, status badges, validation, notifications, image placeholders, modal actions and pagination. Configuration is passed through `Store/AdminComponentModels.cs`; page-specific business rules remain in PageModels/services. Admin colors continue to come from the generated theme token source; `admin.css` contains layout and component rules only.

## 006-A shared editor

Admin wrappers for button, text, textarea, numeric/price, select/searchable select, checkbox/toggle, radio, modal and pagination reuse the existing canonical controls. The controls accept data models and use ModelState-aware HTML helpers; the original public search, quantity and showcase markup is preserved where no admin model is passed. `_ProductEditor` is shared by create/edit. `admin.js` is loaded exclusively by `_AdminLayout` for searchable options and confirmed archive actions. No editor code is loaded by the public layout. Generated theme assets and design tokens are unchanged.

## 006-B metadata components

`_MetadataAdmin` is one shared RTL list/editor for categories, brands, feature definitions, values and product specifications; each page supplies kind, route and data. Shared field, searchable select, pagination, status and action components are reused. Existing variant attribute assignment uses the same select/validation controls. No generated theme changes.

## 006-C pricing and variant controls

Admin number and price components share the same underlying field renderer, supporting exact tenths of a toman where legacy rial values require it. Variant and tier editors use shared labels, inputs, actions, status badges and price display. Public detail quantity/variant selection is a server-rendered GET form with a price table and no admin script or new UI dependency; generated theme comes from `design/store.css`.

## 006-D inventory views

Warehouse and inventory workflows reuse the shared RTL form, status, button and pagination system. `_InventoryFilter` centralizes warehouse/SKU filtering across balances and movement history. The adjustment page displays the selected physical/reserved/available figures, requires a reason and explicit submission confirmation, and never edits a historical ledger row. No generated theme changes.

## 006-E media components

`_AdminImageUploader` and `_AdminImageGallery` are reused for product gallery, category and brand references. Shared controls edit alt, display order and featured selection; the shared confirmation button removes media from display without physical deletion. `_Media` remains the single public product presentation: cards load only the featured thumbnail lazily, details use the optimized image and additional lazy thumbnail links. Category cards and brand cards retain labeled fallbacks. All public CSS is generated from design/store.css.

## 006-E feedback: card and gallery separation

The existing ProductImages.IsFeatured flag designates the single dedicated card image; other photos are independent detail-gallery entries. No gallery photo is promoted automatically. The editor uses separate forms for both roles, links from product list/edit, and opens after saving a draft. The detail album has a keyboard-operable thumbnail selector loaded only on detail pages.

## 006-E selectable video album

The management page groups three sections: card image, independent detail gallery, and detail video uploads, all in the same page. Media videos use unique server-side references, explicit title/order, a bounded form, and administrator-only previews. On product details the shared media component combines gallery photos with video poster thumbnails sorted by display order (photos before videos at ties). Keyboard-operable buttons update one stage, indicate selection with aria-pressed, and start video playback only after explicit selection. Switching away stops the previous video. A detail gallery with no media retains its labeled placeholder; list cards load only the dedicated thumbnail. Video player is responsive and uses browser controls, preload none for initial video, and no store-wide scripts.

## 006-F canonical administration components

The AdminTable, AdminFilterBar and AdminTableRowActions tag helpers own repeated wrapper structure and accessibility, while typed Razor markup supplies each page’s labels, filter fields, rows and bound forms. Every admin table has a labeled keyboard-scrollable region and column headers; filter bars retain GET semantics. The shared validation summary and dynamic dialog live in shared partials. The confirmation component uses the browser-native accessible dialog, prevents unintended POST on cancel, and restores focus. On narrow screens the navigation becomes a horizontal scroll region with a full-width editor, not a fixed narrow side rail. Existing public design tokens and source generator remain authoritative.

## 007 customer account

Customer login, OTP verification and profile reuse the Persian RTL AuthLayout and existing theme and shared validation/notification elements. Phone and code fields use appropriate mobile input modes, labels and autocomplete; verified phone is read-only. Header shows a customer-only account/login link without exposing or mixing the administrator session. All design assets are unchanged; Chrome acceptance covers actual login and responsive pages.

## Product editor workspace and compact forms

Every product-specific Razor page uses the shared ProductWorkspace shell and the same five tabs: information, media, variants/prices, specifications and variant features. Exactly one tab is selected, with the primary green background and white text. The tab strip remains in place while the admin-only script loads the server-rendered panel, and direct links work as ordinary Razor pages. Keyboard focus, RTL arrow navigation, loading/error feedback, and a warning before discarding unsaved edits are part of the component. On narrow screens the tab strip scrolls independently.

Admin forms use explicit full-width grid tracks rather than inheriting storefront form alignment. Short fields are arranged in two columns on wider screens; large text areas, file uploads, sections, and isolated fields span the row. At small widths fields stack in one column. Empty validation summaries and empty field validation messages do not occupy space. Forms keep the original labels, names, constraints and server handlers. Product media card/gallery/video forms remain separate and share the same workspace.

## 007 layout acceptance: symmetry and useful width

Use the full useful width of panels, equal logical-side padding and consistent spacing. The admin filter bar is a shared responsive grid: two equal tracks on desktop, one on narrow mobile, lone/odd final filter spans the full row and actions align consistently. Auth pages use a centered brand and card, full-width controls and actions, no empty validation summary space. The common admin product workspace from PR #4 retains all five tabs and server-backed forms; no storefront business logic changes. These are standing design rules for later form/filter work.

## Product card geometry (standing layout rule)

All homepage, catalog and category cards use the canonical ProductCard and Media partials. The card image slot is a responsive square (including the placeholder), with its size determined by the card width, never by the image's intrinsic dimensions. Center and contain the entire photo; small uploaded images scale to fit and wide/tall photos retain their proportions without cropping or stretching. The title reserves two lines with the full text available in the link/title and on the detail page. The price remains aligned on the same row for single- and multi-variant products. Detail gallery sizing remains independent. Preserve this geometry during later restyling and cart work; visual redesign is separate.

## Minimalist Khatoon product card

The shared card follows the approved reference: white, no normal border/shadow, rounded 1:1 photo, dark-green two-line title, subtle divider, primary-green actual price on the right, and product-details text/left chevron on the left. Stock remains a small real-data status below the footer. The whole card is one semantic link, with keyboard focus; the CTA is text inside that link, not a nested anchor. On narrow two-column mobile cards, price and details use compact separate rows with right/left alignment and no overlap. Hover-capable devices lift the card 5px, add a soft shadow and scale the contained image at most 1.03 over 250ms; reduced-motion users see no movement. All cards in a grid stretch to equal height. Homepage, category, search, catalog and any future related-product grid use this same component. Existing real product photo assets are not replaced with the reference mockup or generated photos. No pricing, inventory, database, or product selection changes.

## 008-A cart UI

Reuse the storefront RTL header, shared price partial and existing theme tokens. Header shows cart unit count; product detail has one variant/quantity selection for quote and add with server POST antiforgery (quote redirects to existing GET). Cart list uses a square contained thumbnail, full product name, real SKU/variant specifications, current unit price and stock warning. Increase/decrease, numeric update and remove are server-rendered, accessible controls; desktop uses three balanced columns and narrow views put quantity controls across the full width under thumbnail and details. Update/remove actions are two equal-width controls on a single row. Guest/login/merge and empty states are explicit. No fake checkout, payment or reserved stock. Existing minimalist product cards remain unchanged.

## Home-only glass design
The approved dark olive and gold homepage is scoped by HomeGlass on the public index only. Existing shared navigation, logo, media, product cards, price and catalog services remain authoritative; other screens keep their preceding design. Homepage hero uses the three existing conceptual scene images from the preserved visual-cleanup branch, not product photography or a flattened reference screenshot. All catalog imagery remains the uploaded media and missing media retains its honest fallback. The full-width hero offers real search and links, manual slide controls, 5-second auto-advance and pause on interaction, hidden tab and reduced motion. Categories use a four-across RTL native scroll-snap carousel (two on mobile), with controls and auto-advance. Featured cards alternate sides; normal cards use uniform square photo frames, fixed two-line title/description, price and stock, and an accessible bag-shaped link to the real product detail/variant selection, not an unsafe implicit variant purchase. Three product columns on large desktops, two on tablet and ordinary mobile, one at the narrowest widths. CSS source and generated theme stay synchronized. Reviews are a presentation scaffold only. No fabricated reviews, brand names, prices, sales ranks, selection metadata, subscription forms or new links are published. Main does not yet contain curated-collection, sales-ranking, reviews or newsletter infrastructure; the existing published product list is displayed honestly. The draft visual-cleanup branch remains untouched.

## Glass product detail
DetailGlass reuses the same glass palette, header/footer, logo, icon, ProductGrid and ProductCard. Only successful product details receive the new presentation. Actual product and variant values supply breadcrumbs, stock capsule, exact server quote, tier table, and technical specifications. Complete SKU combinations are shown as accessible equal option buttons; native select and quote POST remain the no-script fallback. Quantity steppers submit the existing Quote handler and Add still submits the selected SKU and numeric quantity to Cart. A square contained media stage preserves the dedicated detail album (not the independent card photo), video controls/playback and fixed-size thumbnails; single items omit redundant thumbnails. Accessible in-place RTL tabs switch actual information; all information remains visible without JS. Related cards reuse a bounded published-catalog read in the current category; when no same-category product exists a clearly labeled other-store-products fallback uses the same published query (there was no related-product query on master). No unimplemented favorites, reviews, support or newsletter actions are introduced. A category link is the third real quick action. No change to services, entities, database or pricing logic.

## 008-B cart pricing UI
The existing light cart layout adds exact retail/effective unit amounts, real line totals, actual tier discount or labelled premium, and a summary with retail sum, discount, premium and merchandise total. An invalid cart shows the calculation blocker rather than a partial final price; an over-stock/pending-merge quote is clearly provisional. A persistent current-quote review notice uses the existing native POST pattern, with a full-width accessible acknowledgement button. All amounts use PriceDisplay and preserve Persian RTL wrapping and equal controls. The shared glass homepage/product details remain unchanged by the cart-specific CSS.

## Glass cart, live quotes and unified product imagery
CartGlass reuses the established olive/gold palette, shared RTL header/footer and background. The cart has aligned desktop 67/33 panels and stacked responsive rows/summary. Product image and name link to the exact SKU, quantity controls and delete still submit the existing antiforgery handlers, and the original review notice and price amounts remain authoritative. The checkout control is explicitly disabled, because order placement and shipping are not yet implemented. No fake checkout, payment or shipping price. Empty carts show only the empty state.
The product detail quantity stepper and typing obtain an in-place, small server-rendered quote fragment through the existing product route (quoteFragment=1). It uses the same server-selected variant, PricingService and shared PriceDisplay. Requests are debounced and stale requests aborted; add is disabled until the latest valid quantity quote is displayed. The document, gallery and active tabs are not replaced. Native POST quote and cart Add remain the no-script fallback.
All storefront product images use the shared ProductImage partial and Card, Featured, Detail, Cart, Category and Thumbnail presentation modes, including photos selected dynamically in the gallery. Card/carts/thumbnails request existing optimized thumbnails; featured and detail receive existing higher-resolution optimized media. The CSS applies scoped, size-dependent drop-shadow (alpha contour) with contained square frames, stable dimensions, responsive images and reduced motion. The existing encoder preserves PNG/WebP alpha, caps output at 1600px and thumbnails at 400px, never upscales stored pixels, and rejects uploaded SVG. Recommended supplied photos: at least 1200x1200 transparent PNG/WebP with genuine product appearance. Opaque/white-background images need separately prepared, verified transparent derivatives before using this aesthetic; CSS cannot remove the background safely and no visitor-time image processing or original-file replacement is performed. Favorites are not yet implemented; their future image view must use the shared partial. No data, catalog or upload-pipeline changes.

## Customer login and OTP glass scene
Customer Login and Verify share a customer-only nested layout that reuses the storefront glass header, footer, true project logo, palette and typography. A separate optimized conceptual brown Afshari sheep photograph is locally bundled as decorative artwork (generated for the approved reference, not a catalog product image). On desktop the welcome image and text fade into the left of the page, with the login/verify panel on the right; on mobile the same centered full-width controls use a muted background. Both native antiforgery forms, input names, 6-digit OTP validation, secure cookie and redirect remain unchanged. The displayed resend time comes from the existing challenge's LastSentUtc and hourly window (60 seconds / five requests per hour), read only; after the actual interval the existing login route is offered for requesting a new code. Server limits and provider failures remain authoritative. The number remains masked and OTP input is never echoed. Disabled SMS shows a real unavailable state. No fabricated resend, success, method or migration. Admin login and customer profile keep their existing layouts.

## Storefront motion: purchase gradient and featured entrance
The reusable `purchase-cta` class fills the existing green action with a dark-to-lighter brand-green gradient from right to left in 360ms; text and icon never move. Mouse hover, keyboard focus and touch press use the same visual treatment. Disabled actions (including the not-yet-active checkout) never animate or become enabled. Reduced motion uses an instantaneous color change. Homepage featured cards enter alternately from the right and left with a brief 580ms eased translation and fade on first viewport intersection only. Travel is bounded by the actual horizontal gutter; the final card dimensions and document geometry remain unchanged. Above-fold cards, keyboard focus, reduced motion and unavailable JavaScript/animation APIs remain immediately visible. No purchase handlers, routes, pricing or database changes.
