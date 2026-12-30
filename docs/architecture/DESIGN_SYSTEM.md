# تجهیزات خاتون · Design system

Use Persian, RTL, Vazirmatn and semantic HTML. The visual identity uses primary green for actions, dark green for headings, light green for illustrations, white surfaces and a soft grey background. Keep the layout lightweight and responsive. Premier1Supplies is a shopping and navigation reference only. Use original artwork and clearly label temporary product media.

## Generation

Edit design/tokens.json for colors, font, type sizes, spacing, radius, shadow parameters, mobile breakpoint and motion duration. Lengths use CSS pixels and Flutter logical pixels. Motion uses milliseconds. Edit design/store.css for component rules. Run `node design/generate.mjs` at root. Keep generated Store/wwwroot/theme.css and lib/design/theme.dart together. Never edit generated output directly. The generator substitutes BREAKPOINT for media queries. The storefront self-hosts Vazirmatn with OFL.txt. Register Vazirmatn as a Flutter font asset when wiring portal entry points.

## Components

Store/Pages/Shared owns one partial each for Header, Footer, Logo, Banner, CategoryCard, BrandCard, ProductGrid, ProductCard, PriceDisplay, Media, Icon, Button, TextField, NumberField, Dropdown, Checkbox, RadioButton, QuantitySelector and Modal. Use the shared layout and pass data through models. ProductGrid iterates products and delegates each to ProductCard. Only PriceDisplay converts IRR for Razor. The development showcase includes sample controls. Promote sample labels and options to model inputs when used by real forms.

Flutter portal code imports lib/design/widgets.dart for KhatoonSurface and KhatoonButton. Add each further reusable widget once here or in a shared design library as portal features arrive. Never copy page-specific product layouts. Bind each card to a product DTO and keep pricing decisions on the server.

Check wide and narrow RTL layouts, focus visibility, labels, keyboard navigation, reduced motion and readable Persian digits. Use meaningful alt text for real product photography. Decorative icons should remain hidden from assistive technology.


## Storefront and admin visual conventions

- Scope the storefront shell, header, navigation and search to their own classes; do not apply layout styles to every main, form, nav, article or strong element. Keep admin layout rules in admin.css and share the generated tokens and base controls.
- Use the shared 44px minimum control height, visible focus indication and consistent button/field radius. Do not apply text-field borders or padding to checkbox, radio or hidden inputs.
- Product and category grids use equal track widths with stretch alignment. Product cards keep their image area consistent and align prices at the bottom, including when titles wrap. The storefront keeps two columns on typical phones and one below 350px; categories retain three equal tracks on small screens.
- At narrow widths, keep the admin navigation labels visible, wrap filters and contain horizontal table scrolling inside the table wrapper rather than the page. Sign-in uses its own stacked form within the storefront.
- Verify representative home, listing, product detail, component showcase, login and admin pages at 320px, 390px, 768px and 1440px. Confirm that only intentionally scrollable nav/table areas scroll horizontally, buttons remain usable and long names do not overlap neighboring content. These manual visual checks complement the existing catalog smoke test.

## Homepage merchandising

The original promotional images in Store/wwwroot/images/home are illustrative WebP assets, not exact product photography. Keep Persian text as live HTML so it remains accessible, searchable and responsive. The homepage contains a wide hero, two secondary promotional panels, category tiles and recurring product-grid sections. The shared ProductCard remains authoritative for all product lists. Admin-managed product selections use the same cards, with no fabricated old prices, discounts or sale badges.
