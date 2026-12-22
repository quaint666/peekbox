# Peekbox: design mockups

Written 2026-11-11. The screens are drawn for desktop (1440 px wide) and mobile (390 px wide).

**These are the first designs.** In December 2026 the home, builder, item, cart, checkout, order, occasion, hamper, About, blog, legal, sold-out and error pages were redesigned from later mockups that are not in this folder. Where a picture here differs from the site, the site is right; `design-notes.md` and `docs/decisions.md` say what changed.

## The easiest way to look
Open the images in `mockups/` (lossless WebP; any browser or GitHub shows them). They are exports of the design, cropped to the content.

The live, editable design is on the Claude Design canvas: https://claude.ai/artifact/DnDYnQE8yozCogBcBhe4aa (private until the owner shares it from its Share menu).

## Folders

| Folder | What |
|---|---|
| `mockups/customer/` | The 15 customer pages (Vietnamese, light), each as `.desktop.webp` and `.mobile.webp`: 01 home, 02 builder (steps 1 to 3 on one page: budget and date, items, packaging; this image is the start of the page, step 1 current and steps 2 and 3 locked), 03 item detail, 04 review (step 4, a separate page), 05 cart, 06 checkout, 07 order confirmation, 08 blog list, 09 blog post, 10 about and commitments, 11 terms and privacy, 12 track an order, 13 to 15 the occasion pages (Tết; 20/11; 8/3 and 20/10) with their ready hampers |
| `mockups/admin/` | The 11 admin screens, desktop and mobile: login, orders, items and stock, campaigns, settings, delivery cutoffs, coupons, reviews, stats, users, account |
| `mockups/states/` | Pages that appear only after something happens, or small features, desktop and mobile: empty cart, checkout errors, ZaloPay payment failed, builder cards (chosen, sold out, expires before the delivery date, would exceed the budget) with a no-results box, 404, cart coupon error, an item sold out during checkout, search suggestions, added-to-hamper toast, share menu, floating contact and back-to-top buttons, loading skeleton, resume an unfinished hamper, track an order with no match (19), a cancelled order (20), the phone menu open (21), track an order after too many tries (22), the admin account menu on a phone (23), the item page with the Thông tin chi tiết tab open (24) and with Giao hàng và đổi trả open (25) (the tabbed page, built as F66), the builder with the budget and date saved and the items open (26), the builder with items chosen and the packaging open (27), the builder with both field warnings (28), the phone review page with the Tổng kết sheet open (29, phone only), and the review page when an item expires before the delivery date: a red banner, the item marked, and the add-to-cart button disabled (30), "Dùng hộp này" when the box already holds items (31), a ready hamper's item list with an item that has no expiry date (32), the builder's "Danh mục" panel open (33), its "Chọn nhanh" budget panel open (34), a category chosen (35) and an amount picked but not saved yet (36); admin: empty orders day, login locked, empty items, coupons and reviews |
| `mockups/dark/` | Dark mode of all 15 customer pages and of the customer states (`states/`), desktop and mobile |
| `mockups/foundations/` | The palette and type board, the interaction states board (hover, focus, pressed, disabled; light and dark), and the logo as SVG (also in `src/Peekbox.Web/wwwroot/images/logo/`). The logo is a traced vector, so a designer may want to redraw it with sharper corners. |
| `source/` | The design source files (`.dc.html`) and `canvas.json` (the board layout). They only render inside the Claude Design canvas; the photos in them point to files stored in that canvas. Keep them as a backup, or to publish again. They are not a usable frontend (see below). |
| `design-notes.md` | Colours (light and dark), type, shapes, and the product rules the screens assume |

The photos are in `src/Peekbox.Web/wwwroot/images/` and the written content (blog posts, legal text, product data) is in `content/`.

## Not drawn yet
- Dark versions of the admin screens and the admin states (the admin is light for now).

## Placeholders
Anything in [BRACKETS] is a fact the team must fill in. Prices, stock, reviews and statistics are samples. The brands in the site's data are invented (the mockups still show "Thương hiệu A"). All photos are AI-generated placeholders.

## Things that are not obvious
- **The `.dc.html` files in `source/` are not a website.** They are Claude Design canvas files: they use template tags that only that canvas understands, inline styles, and photos stored inside the canvas. Opened in a browser on their own they will not show the design, and they have no working buttons, cart, forms or data. Keep them as a backup. The built pages started from these images and follow `design-notes.md` and `docs/decisions.md`.
- **One builder source draws three images.** `Builder.dc.html` and its dark and phone copies have a `stage` value at the top of their script: "02" draws `customer/02-builder`, "26" draws `states/26-builder-items-unlocked` and "27" draws `states/27-builder-packaging-unlocked` (redrawn 2026-11-16 with the −/+ pill, the photo and name as links, and locked steps shown only as a note).
- **Each screen shows one moment, not behaviour.** Hover and focus looks are drawn once, on the interaction states board in `foundations/`, not on each page. Animation, loading states beyond the skeleton, and tablet width are not drawn. Only 1440 px and 390 px wide.
- **The site is Vietnamese only, so no screen has a language switch.** The 48 desktop and the 48 mobile customer and state screens that used to show a VI/EN button in the header were redrawn without it (2026-11-13), and the admin screens lost their English-name fields and the default-language setting. On every customer screen the light/dark button sits directly to the left of the cart.
- **Photos are AI-generated placeholders**, about 508 px, with a faint Gemini mark in a corner. A shop that promises trust needs real photos of the real products.
- **Contrast** of the main colour pairs was calculated (all text at least 4.5 to 1); it was not tested on real screens or with a screen reader.
