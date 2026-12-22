# Functions

Last edited: 2026-12-22

What each part of the site does. The IDs (F01 and so on) are reused in the sitemap, the use cases and the front-end plan.

**Priority:** **M** must have, **S** should have, **C** could have.
**Sim** means a stand-in with no real behaviour. None is left in the shop's code paths except the two settings that choose it: `Payment:Mode` (`StandIn` or `ZaloPay`) and `Email:Mode` (`log` or `send`).

| ID | Function | Where | Pri |
|---|---|---|---|
| **Whole site** | | | |
| F01 | Header: logo, menu (Trang chủ, Tạo hộp quà, Dịp, Giới thiệu, Blog, Tra cứu đơn hàng; "Dịp" jumps to the occasion cards on the home page and opens a menu of the six occasion pages on hover), cart link with item count | all | M |
| F02 | Dropped (2026-11-11): the site is Vietnamese only, so there is no language switch. The number is kept so the other F-numbers do not change | all | – |
| F03 | Light/dark button; follows the system by default; the choice is remembered | all | M |
| F04 | Footer on every customer page and every state: brand line, Khám phá (Tạo hộp quà, Giới thiệu, Blog, Tra cứu đơn hàng), Dịp (the six occasions), contact (the shop's phone, email and address from the `Shop` settings), and Điều khoản · Chính sách bảo mật in one small line at the bottom; round phone and Zalo buttons under the brand; and a last line saying this is a UEH student project, not a real shop. The one exception is the phone share sheet, which shows only the screen | all | M |
| F05 | Season banner for one occasion, chosen in the admin's campaigns screen (`Banner__Occasion` is only the starting value), no dates | Home, Builder | S |
| F06 | Floating contact button: Zalo, phone, email, support hours [placeholders] | all | S |
| F07 | Back-to-top button after scrolling | all | C |
| F67 | Hover, keyboard-focus, pressed and disabled looks for buttons, links, fields, cards and table rows; hover only where a mouse exists; movement is dropped for "reduce motion" (see the Interaction states board) | all | M |
| F08 | Toast messages ("added to hamper", "link copied") | all | S |
| F09 | Not-found page with links home and to the builder, and support hours | 404 | S |
| F10 | A part that is being reloaded and is slow is dimmed (no skeletons, decision 2026-11-22) | Builder, Cart, Checkout | C |
| **Home** | | | |
| F11 | Hero with the promise and a button to start a hamper | Home | M |
| F12 | The current season's ready hampers, three commitments with pictures, and cards for the other five occasions | Home | M |
| F13 | Banner "you have an unfinished hamper": continue or start over. Built on the home page only: the builder already is the unfinished hamper, and its box has its own "Xóa hộp" | Home | S |
| **Builder** | | | |
| F14 | Set the budget (typed, or the seven quick amounts, 300.000đ to 10.000.000đ) and the delivery date | Builder | M |
| F15 | The next date of the occasion and the days left under the title (the dates are in `content/data/occasion-dates.json`); starter hampers per occasion, each with its own page (photo, a strip of its items, a packing slip, other hampers of the same budget); "use this hamper" fills the box, still checked for shelf life. Step 2 of the builder links to the season's occasion page ("Xem hộp quà có sẵn"; its "Hộp gợi ý" strip was removed 2026-12-20) | Occasion pages | S |
| F16 | Item cards: photo, name, price, weight, origin, expiry, and why it cannot go in when it cannot | Builder | M |
| F17 | Search items, ignoring accents and case, with suggestions grouped as items and categories | Builder | S |
| F18 | Category tabs; filters by price range, brand and origin with counts; checkbox "only items in date for the delivery date" (on by default) with a message saying how many are hidden; a grid shows 24 items, "Xem thêm" 24 more (decision 2026-12-20) | Builder | M |
| F19 | Sort: default, price up, price down, expiry latest, name A to Z | Builder | S |
| F20 | Add an item, change its quantity, remove it | Builder | M |
| F21 | Budget bar: goods and packaging against the budget, and what is left. An item that would exceed what is left is disabled and its card says "Vượt ngân sách X". Delivery is not counted | Builder | M |
| F22 | Shelf-life check: expiry must be later than the delivery date plus the margin (7 days, fixed in `BuilderLimits.ShelfMarginDays`). An item too early shows its expiry day in red and "Hết hạn trước ngày giao" | Builder | M |
| F23 | Sold-out items disabled | Builder | M |
| F24 | "Continue" to packaging | Builder | M |
| F25 | The hamper in progress is saved on the server and found again by a cookie | Builder | M |
| **Item page** | | | |
| F26 | Photo, name, brand, price, one list of five facts (expiry, weight, origin, brand, allergens; no production date, see decisions 2026-11-16) | Item | M |
| F27 | In-date check for the chosen delivery date, said in the action block: "Món này còn hạn đến ngày giao", or a red line with both days and "Đổi ngày giao" | Item | M |
| F28 | Action block: add to hamper with the budget bar; with no box, a link to step 1 that returns to the item | Item | M |
| F29 | Description; ingredients, allergens, storage and "last reviewed" date [placeholders] | Item | S |
| F30 | Reviews: a customer with a delivered order that holds the item can write one (order number and sender's phone); it shows after the shop approves it. No invented reviews | Item | C |
| F31 | Share: copy link, system share sheet (no Facebook link, H 2026-12-01) | Item | S |
| F32 | "Recently viewed" strip | Item | C |
| F62 | Gallery: a main photo and up to 4 thumbnails; a tap or click shows that photo (on a phone, swipe). **Not built:** it waits for real photos (one photo per item today) | Item | S |
| F63 | Rating summary under the name (average and count, a link to the reviews) and, in the reviews box, the average with a bar for each star count | Item | S |
| F64 | Quantity stepper beside "Thêm vào hộp quà"; the card says what is left of the budget after adding; on a phone the add bar stays at the bottom of the screen | Item | M |
| F65 | "Hay đi cùng món này": up to 4 other items with an add button; items that would exceed the budget or expire before the delivery date are disabled as in the builder | Item | C |
| F66 | Four sections one after another instead of tabs: Mô tả, Thành phần và bảo quản, Giao hàng và đổi trả, Đánh giá (each has an address). The allergens are a row of the facts under the price and a row of "Thành phần và bảo quản" | Item | S |
| **Packaging and review** | | | |
| F33 | Packaging choice: kraft box 0đ, hard box with bow +40.000đ, rattan basket +70.000đ [sample fees]; chosen on step 2 and changed on the review page by pressing a picture | Review | M |
| F34 | List of the items in the hamper on the review page: change the amount, or remove an item after it asks | Review | M |
| F35 | Block when an item is expired for the date: a warning that names the items, with "Bỏ món hết hạn" (all of them at once) and "Đổi ngày giao"; the cart button is off until then | Review | M |
| F36 | Summary: goods, packaging, total (tax included), budget left; add to cart | Review | M |
| **Cart** | | | |
| F37 | Show the hamper (read-only lines); "Sửa hộp" opens the review page; "Xóa hộp" asks first | Cart | M |
| F38 | Coupon code, with errors (expired, not valid) | Cart | S |
| F39 | Totals: goods, packaging, delivery fee "calculated next", subtotal | Cart | M |
| F40 | Empty-cart state | Cart | S |
| **Checkout** | | | |
| F41 | Form: sender (name, phone, email); recipient (name, phone); address with a ward list and one line for house number and street (one field, as Bloomy) | Checkout | M |
| F42 | Delivery date with a "day is full, nearest free day is…" message; time window (morning, afternoon, evening) | Checkout | S |
| F43 | Card message (optional); "hide prices inside the hamper" checkbox | Checkout | S |
| F44 | Payment choice: ZaloPay or cash on delivery. ZaloPay is real against ZaloPay's sandbox when `Payment:Mode` is `ZaloPay`; a stand-in marks it paid at once otherwise | Checkout | M |
| F45 | "I need a company invoice" checkbox | Checkout | C |
| F46 | Field checks with an error summary and messages; keeps what was typed | Checkout | M |
| F47 | Order summary with the delivery fee by ward | Checkout | M |
| F48 | Place the order: makes an order number and saves the order in the database | Checkout | M |
| F49 | Payment-failed page: retry (a new ZaloPay attempt) or switch to cash on delivery; "Tôi đã thanh toán" asks ZaloPay | Order | S |
| F50 | "An item sold out meanwhile" notice: item removed, pick a replacement | Checkout | C |
| **Confirmation** | | | |
| F51 | Order number, thanks, status strip (New, Processing, Out for delivery, Delivered; or a cancelled notice), items, delivery details | Confirmation | M |
| F60 | Track-an-order page: order number and sender's phone; one message for any mismatch; rate-limited; a match redirects to the confirmation page | Track | M |
| F61 | The confirmation email carries the link to the confirmation page (the email is optional at checkout; sent by Resend when `Email:Mode` is `send`, else logged) | Email | S |
| **Content** | | | |
| F52 | Blog list: one row per post with its topic, first paragraph and reading time | Blog | S |
| F53 | Blog post with related posts and a call to action | Blog post | S |
| F54 | About and Commitments, including how the safe expiry rule works | About | M |
| F55 | Terms and Privacy with a table of contents | Legal | M |
| **Admin (built after the front end is done; not in the first report)** | | | |
| F56 | Login with username, password and a 2-step code. User name and password (5 wrong passwords lock the account for 15 minutes); the 2-step code (TOTP, with recovery codes) is on when an Owner turns it on in the account page and `Admin__TotpKey` is set | Admin | S |
| F57 | Orders: filter by date, status and search; open an order and change its status. Shows the orders placed on the customer side | Admin | S |
| F58 | Items and stock: search and status filter, edit form | Admin | S |
| F59 | Campaigns, delivery cut-offs, coupons, reviews, settings, stats, users, account | Admin | S |
| F68 | Account chip at the bottom of the admin sidebar (initials, name, role, a bordered "Đăng xuất" button). On a phone it is an initials button in the header that opens a small menu with Tài khoản and Đăng xuất | Admin | S |
| F69 | Admin roles Owner, Manager and Staff. The role and the on/off flag are read from the database on every admin request, so a changed role or a switched-off person counts at once. The first owner is made at start from settings. Every admin action asks for a role (a test fails for one that does not) | Admin | S |
| F70 | Cancel an order: from Mới, Đang chuẩn bị or Đang giao, by an admin; stock goes back; for a paid ZaloPay order the admin then records the refund ("ghi nhận đã hoàn tiền"; the money itself is returned in ZaloPay's portal) | Admin | S |
| F71 | "Đặt lại hộp này" on the order page: the order's items, same amounts, and its packaging go into the visitor's box; asks first when the box holds items; refused whole when any item is short of stock | Order | C |
| F72 | "Thêm vào lịch": the delivery day and window as a calendar file (`/orders/{token}/delivery.ics`), no phone number in it; not for a cancelled or delivered order | Order | C |
| F73 | The delivery fee in the cart, by the ward chosen there (the same three rings as at checkout; the cart updates without a reload) | Cart | S |
| F74 | Dropped (2026-12-19): "Bạn tặng ai?" left the builder to keep step 1 short; "Hoặc chọn một hộp có sẵn" leads to the ready hampers instead (`docs/decisions.md`). The number is kept so the other F-numbers do not change | Builder | – |
| F75 | The delivery date typed as dd/mm/yyyy, and the next seven days as buttons; a full or closed day is marked "Kín" and cannot be picked | Builder | S |
| F76 | Share card (the picture and text shown when a link is pasted into Zalo, Facebook or Messenger) for an item, a ready hamper, an occasion page and a blog post | Item, Hamper, Occasion, Blog | S |
| F77 | Undo after taking the last one of an item out of the box: "Hoàn tác" for 6 seconds, through the same checks as an add | Builder | C |
| F78 | `/robots.txt` and `/sitemap.xml` for search engines; a canonical link on every page that can be indexed | all | S |
