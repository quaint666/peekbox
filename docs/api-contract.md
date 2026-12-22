# API contract

Last edited: 2026-12-22

**Status:** in use, brought up to date 2026-12-22. The site is server-rendered (see `docs/architecture.md`), so there is no HTTP contract between a front end and a backend: products, packaging, campaigns, settings, delivery days, wards, delivery fee, coupons, orders and the admin are plain C# in controllers and services. This page keeps what is shared: the conventions and the request map (every address with its methods). The only machine-to-machine address is the ZaloPay callback; the scripts fetch the same HTML pages a browser would.

Where a row names a function, it is an F-number from `docs/functions.md`.

## Conventions

- **JSON, UTF-8.** The only JSON the site reads and writes is the ZaloPay callback, with ZaloPay's field names. The shared cases in `tests/vectors/pricing.json` use `snake_case`, and the C# tests map them.
- **Money:** whole dong as an integer, tax included (for example `180000`). Never a decimal or a string.
- **Dates:** `YYYY-MM-DD`, Vietnam local date. **Timestamps:** ISO 8601 with offset (`2027-01-15T08:30:00+07:00`).
- **Items are identified by `slug`.** Orders are identified publicly by an unguessable `token` (at least 128 random bits), never by a counting number. The shop-facing **order number** (`PEEK000123`) is for people only.
- **The server decides.** Prices, the safe-expiry rule, the budget cap, stock and delivery-day availability are checked on the server. The shared cases in `tests/vectors/pricing.json` define the rules, and the C# tests must pass them.
- **Errors** are Vietnamese messages on the page. There is no error-code list; a JSON endpoint of our own, if one is added, answers errors as `application/problem+json` (RFC 9457).
- **Safe to repeat:** placing an order must never create two orders (the Back button, a double click). The server checks that the hamper was not already ordered.
- **Security headers** are set by the server on every response, not by a `<meta>` tag: the content security policy, `Referrer-Policy: no-referrer`, `X-Content-Type-Options: nosniff` and a `Permissions-Policy` that switches off the camera, microphone, position, payment and USB. The server does not send a `Server` header. A page that has not said how it may be cached is `Cache-Control: private, no-cache` (it shows the visitor's own cart count); a page with a form, and the order page, are `no-store`.
- **Rate limits:** 20 orders, 10 order lookups, 20 new hampers (a first "Lưu" or "Chọn hộp này" with no hamper of one's own), 20 discount-code tries and 10 failed admin sign-ins per 15 minutes per address (`appsettings.json`, `RateLimits`). A refused order, lookup or admin sign-in gets its page with a note and a 429; a refused new hamper gets the 429 page ("Bạn thao tác hơi nhanh") and `Retry-After: 900`; a refused discount code goes back to the cart with a note under the field. Starting, retrying or checking a ZaloPay payment counts as an order (refused: back to the order page with a note), a review counts as a lookup, and "Đặt lại hộp này" without a hamper counts as a new one. At most 2 admin sign-in tries (password or 2-step code) are checked at once and 10 wait; any more get the sign-in page with a 429.

## Pages and forms

Pages are Razor views, and every change a visitor makes (set the budget, add or remove an item, check out) is a form post that redirects to the next page. Every address is in `Navigation/SiteLinks.cs`, each action names its own route, and `RoutesTests` lists them all.

## Request map

Every address the site answers, with the methods it takes. Any other method on these addresses is a 405, and any other address is a 404 (`RequestMapTests` checks both, and that this table is the same list as `RoutesTests.Expected`). Pages answer `GET` and `HEAD`; every change a visitor makes is a `POST` with an anti-forgery token, and a value that cannot be bound is a 400 (`RefuseUnboundValuesFilter`). `/error` and `/not-found` have no method rule: the framework re-runs them to show its pages.

| Address | Methods | What |
|---|---|---|
| `/` | `GET,HEAD` | The home page |
| `/about` | `GET,HEAD` | About and commitments (F54) |
| `/admin` | `GET` | Goes to the orders. Signed-in staff only |
| `/admin/coupons` | `GET,HEAD` | The discount codes, and the open one (`coupon`) or the empty form (`create=true`) (F59). Manager and Owner only |
| `/admin/coupons/{id:int}/save` | `POST` | Makes a code (id 0) or edits one: kind, size, minimum, dates, most uses; never the code or the uses (F59) |
| `/admin/settings` | `GET,HEAD` | The shop settings form: contact details, season banner, orders one delivery window takes (F59). Owner only |
| `/admin/settings` | `POST` | Saves them to the database; the saved values win over the environment from then on (F59) |
| `/admin/users` | `GET,HEAD` | The people who can sign in, and the open one (`user`) or the empty form (`create=true`) (F59). Owner only |
| `/admin/users/{id:int}/save` | `POST` | Makes a person (id 0) or edits one: display name, role, on or off; the last active Owner cannot be demoted or switched off (F59) |
| `/admin/users/{id:int}/password` | `POST` | The Owner types a new password for a person; their other sessions end (F59) |
| `/admin/delivery` | `GET,HEAD` | The delivery sheet of one day (`date`, none means today), by window, to print: recipient, phone, address, items, card message, hide-prices flag, what to collect. Cancelled orders left out. Any signed-in staff |
| `/admin/audit` | `GET,HEAD` | The audit log: who changed what, newest first, 50 a page (`page`), filter `kind` (the kind of change) and `user` (wave 4a). Owner only |
| `/admin/cutoffs` | `GET,HEAD` | The delivery limits: the general rule (days ahead, time of day) and the days with their own rule; `day` opens one, `create=true` an empty form (wave 4a). Manager and Owner |
| `/admin/cutoffs/rule` | `POST` | Saves the general rule (wave 4a) |
| `/admin/cutoffs/day` | `POST` | Makes or changes a special day: closed, limited to a number of orders, or open with a note (wave 4a) |
| `/admin/cutoffs/day/delete` | `POST` | Removes a special day's own rule (wave 4a) |
| `/admin/campaigns` | `GET,HEAD` | The season campaigns, and the open one (`campaign`) or the empty form (`create=true`) (wave 4a). Manager and Owner |
| `/admin/campaigns/{id:int}/save` | `POST` | Makes a campaign (id 0) or edits one: occasion, name, banner line, dates, accent |
| `/admin/campaigns/{id:int}/delete` | `POST` | Deletes a campaign |
| `/admin/reviews` | `GET,HEAD` | The reviews as tabs (`status`: `pending` (default), `approved`, `hidden`) with their counts (F30, wave 4b). Manager and Owner |
| `/admin/reviews/{id:int}/decide` | `POST` | Approves or hides a review (`to`: `approved` or `hidden`), one conditional update (F30) |
| `/admin/stats` | `GET,HEAD` | The stats: orders, revenue, average, items blocked by expiry, orders per day, the builder funnel, top items, and more; `range` is 7, 30 (default) or 90 days (wave 4c). Manager and Owner |
| `/admin/login/code` | `POST` | The second step of the sign-in for a person who turned the 2-step code on: the pending box and a 6-digit code or a recovery code (wave 4c) |
| `/admin/account/2fa` | `GET` | The setup page: the key to type into an authenticator app (wave 4c). Owner only |
| `/admin/account/2fa/enable` | `POST` | Confirms the first code, stores the encrypted secret, shows 10 recovery codes once (wave 4c). Owner only |
| `/admin/account/2fa/disable` | `POST` | Turns the person's own 2-step code off with the password and a code (wave 4c); the wrong try that locks the account ends every session. Owner only |
| `/admin/users/{id:int}/2fa-off` | `POST` | An Owner turns off another person's 2-step code (wave 4c) |
| `/admin/items` | `GET,HEAD` | The items with filters (`status`: `out`, `low`, `expired`; `category`; `q`) and the open item (`item`) (F58). Signed-in staff only |
| `/admin/items/export.csv` | `GET` | The items as a CSV file (slug, name, price, stock, expiry), formula-guarded (wave 4a). Manager and Owner |
| `/admin/items/import` | `GET,HEAD` | The CSV import page (wave 4a). Manager and Owner |
| `/admin/items/import` | `POST` | Reads an uploaded CSV and shows every change and every problem; writes nothing (wave 4a) |
| `/admin/items/import/apply` | `POST` | Writes the previewed changes in one transaction or none, refusing when a stock changed meanwhile (wave 4a) |
| `/admin/items/{id:int}/save` | `POST` | The form of one item: stock for every staff member, the other boxes for Manager and Owner (F58) |
| `/admin/orders` | `GET,HEAD` | The orders of one delivery day (or every day) with filters (`date`, `status`, `q`, `pay`: `unpaid` or `refund`) and the open order (`order`) (F57). Signed-in staff only |
| `/admin/orders/{id:int}/save` | `POST` | Move an order one step forward, or cancel it (F70: items back to stock, the code's use back), and save its tracking code and note, in one conditional UPDATE (F57). Signed-in staff only |
| `/admin/orders/{id:int}/reverify` | `POST` | Ask ZaloPay again whether an unpaid order was paid (a callback that never came, a payment after a cancel). Signed-in staff only |
| `/admin/orders/{id:int}/refunded` | `POST` | Record that the money of a cancelled, paid ZaloPay order was returned in ZaloPay's portal (paid to refunded). Signed-in staff only |
| `/admin/account` | `GET,HEAD` | The signed-in person's account: change password, sign out of every device (F68, F59 account). Signed-in staff only |
| `/admin/account/password` | `POST` | Change the password: the current one is checked and counted; on success the other sessions end, and the wrong try that locks the account ends every session, this one too. Signed-in staff only |
| `/admin/account/sign-out-everywhere` | `POST` | End every session of this account, this one included. Signed-in staff only |
| `/admin/denied` | `GET` | "You may not open this screen" (403), for a role that is not enough. Signed-in staff only |
| `/admin/login` | `GET,HEAD` | The admin sign-in page (F56). Anyone |
| `/admin/login` | `POST` | Sign in with a user name and password; 5 wrong passwords lock the account for 15 minutes; an address may fail only so often (`RateLimits:AdminLoginFailuresPer15Minutes`). Anyone |
| `/admin/logout` | `POST` | Sign out. Anyone |
| `/blog` | `GET,HEAD` | The blog list (F52) |
| `/blog/{slug}` | `GET,HEAD` | One blog post (F53) |
| `/builder` | `GET,HEAD` | Step 1 of the builder: budget and delivery date (2026-12-19 redesign). `?from=item&on={slug}` (from an item page) is kept in the form as hidden fields when `slug` is an item |
| `/builder` | `POST` | Save the budget and the delivery date (both needed), then go on to `/builder/chon-mon`; with `from=item` and the slug of an item in `on`, back to `/items/{slug}#them` instead (any other value: `/builder/chon-mon`) |
| `/builder/chon-mon` | `GET,HEAD` | Step 2: the items and packaging (F16 to F20, F33); without a saved budget and a date that can still be delivered, back to `/builder` |
| `/builder/packaging` | `POST` | Choose the packaging |
| `/builder/quantity` | `POST` | Add, change or remove an item (a quantity of 0 removes it). `from=item&on=<slug>`: come back to that item's page at "Hay đi cùng" (an unknown `on` is ignored) |
| `/builder/review` | `GET,HEAD` | Step 3: review and change the box before the cart (F33 to F36); an empty box shows its own card; without a saved budget and a date that can still be delivered, back to `/builder` |
| `/builder/review/bo-mon-het-han` | `POST` | "Bỏ món hết hạn": takes every item that expires before the delivery date out of the box |
| `/cart` | `GET,HEAD` | The cart |
| `/cart/add` | `POST` | Put the box in the cart |
| `/cart/clear` | `POST` | Empty the cart |
| `/cart/coupon` | `POST` | F38: apply a discount code (rate limited; a refused code comes back as a line under the field) |
| `/cart/coupon/remove` | `POST` | F38: take the code off |
| `/checkout` | `GET,HEAD` | The checkout form |
| `/checkout` | `POST` | Place the order |
| `/checkout/soldout` | `GET` | Where the checkout sends a visitor whose item sold out; offers replacements ("+ Thêm" posts to `/builder/quantity?from=soldout` and comes back). Kept until `/checkout` or `/cart` is opened, at most 30 minutes |
| `/dip/dung-hop` | `POST` | "Chọn hộp này": put a ready hamper in the box |
| `/dip/{id}` | `GET,HEAD` | One occasion page (F15); `ngan-sach` (a number: one of the occasion's budgets, else all) and `hop` (a hamper slug shown on the page, else the cheapest) choose the cards and the slip |
| `/error` | `any` | The error page, shown by the exception handler only (a direct visit is a 404) |
| `/hop/{slug}` | `GET,HEAD` | One ready hamper |
| `/items/{slug}` | `GET,HEAD` | One item |
| `/items/{slug}/review` | `POST` | A review of the item by a customer with a delivered order that holds it (order number and sender's phone); pending until approved; limited like the track page (F30, wave 4b) |
| `/legal` | `GET,HEAD` | Terms and privacy (F55) |
| `/not-found` | `any` | The 404 and 400 pages, shown by the status-code handler only |
| `/orders/{token}` | `GET,HEAD` | One order, by its unguessable token |
| `/orders/{token}/again` | `POST` | Wave 5, "Đặt lại hộp này": puts the order's items and packaging in the visitor's box; asks first (`replace=true`) when the box holds items; refused, back to the order page, when an item is short |
| `/orders/{token}/delivery.ics` | `GET` | Wave 5: the delivery day as a calendar file (an attachment; 404 for an order that is cancelled or delivered) |
| `/orders/{token}/payment` | `GET,HEAD` | F49: the payment-failed page (an order whose ZaloPay payment failed; any other order goes to its own page) |
| `/orders/{token}/payment/retry` | `POST` | F49: try the payment again (in ZaloPay mode: a new payment attempt) |
| `/orders/{token}/payment/start` | `POST` | ZaloPay mode: a new payment attempt, then the order page with the link to pay (a link, not a redirect from the form) |
| `/orders/{token}/payment/verify` | `POST` | ZaloPay mode, "Tôi đã thanh toán": asks ZaloPay (`/v2/query`) and marks the order paid only on what it says |
| `/orders/{token}/payment/cash` | `POST` | F49: switch the order to cash on delivery |
| `/track` | `GET,HEAD` | The order lookup form |
| `/track` | `POST` | Look an order up |
| `/api/payments/zalopay/ipn` | `POST` | ZaloPay calls this, not the browser. No anti-forgery token: the signature (key 2, constant time) on the body is the proof, checked before anything is read or changed. Answers JSON `{ return_code, return_message }`: `1` stop sending (paid, repeat, or an id that matches no order), `-1` wrong and do not send again (bad signature, bad body, wrong amount), `0` our fault, send again. Finds the order by the attempt id, or by the order number inside an older attempt's id |
| `/healthz` | `GET,HEAD` | The health check (a minimal endpoint, not a controller): `ok` |
| `/robots.txt` | `GET,HEAD` | What a crawler may fetch (a minimal endpoint): everything, and the address of the sitemap |
| `/sitemap.xml` | `GET,HEAD` | The pages worth a search result (a minimal endpoint): the home page, the builder, About, Legal, the blog and its posts, each occasion, ready hamper and item |

## JSON endpoints

No JSON endpoint of our own is built. `POST /api/orders/quote` (price a hamper without placing it, for a live budget bar) was planned in the first draft; it is not needed, because the builder's live bar and search fetch the same HTML page and swap the parts that changed (`Scripts/builder.ts`, `Scripts/lib/page.ts`). Add a JSON endpoint only for a caller that is not a page of this site.

## What is fixed, and what is not

Fixed: PostgreSQL, the conventions above, and the rules in `tests/vectors/pricing.json`.
Open: a ZaloPay application of Peekbox's own (staging and production use the sandbox).
