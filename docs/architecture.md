# Architecture

Last edited: 2026-12-22

**Status:** in use; checked against the code at `6e0eb9c` on 2026-12-22, with staging and production running. This page says how the Peekbox app is put together, so the pages, the server code and the reviews all follow one plan: C4 diagrams from the system down to the code (context in section 1, containers in 2, components, data and states in 13), four journeys (14), where it runs (15), why each choice and not another (16) and what the design does not give (17); sections 3 to 12 are the rules and the reference. Every arrow names the file that shows it. The reasons come from `docs/decisions.md` or from the owner; where no reason was written down, the text says **why: not recorded**. The diagrams are Mermaid, which GitHub draws; the text beside each says the same in words.

**Principle:** use what ASP.NET Core provides before inventing our own way. If we do something differently, this page says why.

## 1. What we build

One web app, in one repository:

- **ASP.NET Core MVC** on **.NET 10 (LTS)**, with **Razor** views (`.cshtml`).
- **PostgreSQL**, reached through **Entity Framework Core** (the Npgsql provider).
- Plain **CSS** (the design tokens already in this repo) and a little **TypeScript** that runs in the browser.
- **Vietnamese only.** There is no language switch.

The server makes the pages. The browser shows them.

```mermaid
flowchart TB
    shopper["<b>Shopper</b><br/>[Person]<br/>Anyone building and ordering a hamper:<br/>no account, on a phone or a laptop"]:::person
    staff["<b>Shop staff</b><br/>[Person]<br/>Owner, Manager or Staff: orders, items,<br/>coupons, reviews, settings"]:::person
    peek["<b>Peekbox</b><br/>[Software system]<br/>Budget-first gift hampers: builder, cart,<br/>checkout, payment, order tracking, admin"]:::system
    zalo["<b>ZaloPay</b><br/>[External system]<br/>Takes the payment, calls back when paid<br/>(sandbox only today)"]:::ext
    resend["<b>Resend</b><br/>[External system]<br/>Sends the confirmation email<br/>and the shop's order notice"]:::ext
    shopper -->|"Builds, orders, tracks<br/>HTTPS"| peek
    staff -->|"Runs the shop<br/>HTTPS, sign-in and 2-step code"| peek
    peek -->|"Creates a payment, asks if it was paid<br/>HTTPS, signed with key 1"| zalo
    zalo -->|"Says a payment was made<br/>HTTPS callback, signed with key 2"| peek
    shopper -.->|"Pays on ZaloPay's own page"| zalo
    peek -->|"Sends an email<br/>HTTPS API"| resend
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef system fill:#1168bd,stroke:#0b4884,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

A **shopper** needs no account: the unfinished hamper is a row in the database found again by a cookie (section 7). **Staff** sign in with a user name, a password and, when an Owner has turned it on, a 2-step code (`Security/Admin/`). The two outside services are each optional in the code: `Payment:Mode` and `Email:Mode` choose a stand-in that does not call them (sections 10 and 16). ZaloPay's gateway is called from `Services/ZaloPay/ZaloPayClient.cs` and calls us at `/api/payments/zalopay/ipn` (`Controllers/PaymentsController.cs`); Resend is called from `Services/Email/ResendEmailSender.cs`.

## 2. How a request works

```
browser ──► Controller ──► Service (rules: price, budget, expiry)
                │               │
                │               └──► EF Core ──► PostgreSQL
                ▼
           Razor view (HTML) ──► browser
```

- A **controller** receives the request, asks a **service** to do the work, and picks a **view**.
- A **view model** is a small class holding exactly what one page needs. The view only draws it.
- A visitor's action (add an item, check out) is a form post. The server does the work and redirects to the next page, so the Back button never repeats it.
```mermaid
flowchart TB
    shopper["<b>Shopper or staff</b><br/>[Person]"]:::person
    subgraph device ["Their device [a browser]"]
        pages["<b>Pages and scripts</b><br/>[Container: HTML, CSS, TypeScript]<br/>Server-made pages, scripts only add<br/>behaviour (live search, toasts, date box)"]:::container
    end
    subgraph host ["The host"]
        app["<b>Peekbox app</b><br/>[Container: ASP.NET Core 10 MVC, Razor]<br/>Pages, rules, admin, payment, email,<br/>two background timers"]:::container
        db[("<b>Database</b><br/>[Container: PostgreSQL 19]<br/>Catalogue, hampers, orders, admin users,<br/>settings, audit log, data-protection keys")]:::container
        bundle["<b>Migration bundle</b><br/>[Container: /app/efbundle, same image]<br/>Run before each start, the app does not migrate itself"]:::container
    end
    zalo["<b>ZaloPay</b><br/>[External system]"]:::ext
    resend["<b>Resend</b><br/>[External system]"]:::ext
    shopper --> pages
    pages -->|"HTML and form posts, background fetches of the same pages<br/>HTTPS"| app
    app -->|"SQL through EF Core and Npgsql"| db
    bundle -->|"Applies migrations, fills empty tables"| db
    app -->|"HTTPS"| zalo
    zalo -->|"Callback"| app
    app -->|"HTTPS"| resend
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef system fill:#1168bd,stroke:#0b4884,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

- **Each action names its own address**, from `Navigation/SiteLinks.cs` (`[HttpGet(SiteLinks.BuilderPath)]`), and a form's `action` reads the same constant. There is no `{controller}/{action}/{id?}` route, so a page has exactly one address; `RoutesTests` lists them all (decision 2026-11-17).

## 3. Server and browser

| | Server | Browser |
|---|---|---|
| Prices, totals, budget left | Yes, all of them | Shows them |
| Expiry check against the delivery date | Yes | Shows the result |
| Stock, coupons, delivery days | Yes | Shows the result |
| Search and sort in the builder | Yes (a GET form) | Shows the result |
| Page HTML | Yes (Razor) | Never builds page HTML |
| Theme switch (light and dark), small page behaviour | No | Yes (TypeScript) |
| Live budget bar and live search in the builder | Answers with the same HTML page | Fetches the page and swaps the parts that changed (`Scripts/builder.ts`, `Scripts/lib/page.ts`) |

The builder is plain form posts that work with no JavaScript; the live budget bar, the search and the date box are scripts added on top, and a script that fails leaves the plain page working.

## 4. Where the code goes

The layout below is what exists (checked 2026-12-22).

```
src/Peekbox.Web/
  Controllers/      one per area: Home (and the error page), Builder, Items, Occasions, Hampers, Cart, Checkout, Orders, Track, Blog, Pages (about, legal), Payments (ZaloPay's callback); Admin/ for the admin screens
  Models/           view models, and the posted forms with their checks (CheckoutForm and CheckoutCheck)
  ViewComponents/   a piece of the layout that needs data: the header's cart link, the occasion links of the header menu and the footer (from the home content file, so no database), the resume and season banners, the admin's account chip
  Content/          page text read from content/ (home.json, the blog, About, the legal texts), loaded once at start; read-only
  Services/         the rules: pricing, budget, expiry, orders, payment (ZaloPay/), email (Email/), the admin's rules, rate limits, the hamper cookie (one place, no copies)
  Data/             the database context, entity classes and seed code
  Migrations/       EF Core migrations: generated by "dotnet ef migrations add", never edited by hand (squashed into one InitialCreate on 2026-11-17; later ones are added on top)
  Formatting/       money and dates as Vietnamese readers write them (Vnd, VnDate)
  Views/            Shared/_Layout (header, footer), one folder per controller
  Security/         the content security policy and the other headers, the cross-site check, the secret tokens, and Admin/ (sign-in, roles, the 2-step code), written once
  Navigation/       every address (SiteLinks), the ids addresses jump to (Anchors), ReturnTo, and the icons
  Scripts/          the TypeScript source, with Scripts/lib/ for what two scripts share and for the parts of one big script that keep a state of their own (builder.ts uses box-say, box-undo, box-packaging, search-pin and phone-hints); npm run build compiles it to wwwroot/js
  wwwroot/          css, fonts, images, and the compiled TypeScript
tests/              C# tests that load tests/vectors/pricing.json
```

The existing `design/`, `content/` and `docs/` folders stay as they are.

## 5. Data

- **The entity classes are the source of the schema.** We use EF Core code-first **migrations**: `dotnet ef migrations add` creates a migration, and the migration files are kept in the repository.
- **Applying migrations:** on a developer machine, `dotnet ef database update`. A deployment runs the migration bundle from the image before each start (16.11); the app does not migrate itself.
- **Seed data** (the 125 sample products and the rest of `content/data/`) is loaded by EF Core's `UseSeeding`, which the docs recommend for larger data. `HasData` is not used for the catalogue.
- **Reading and writing data:** the services in `Services/` take the `PeekboxDbContext` directly (no repository classes on top; no controller uses it, checked 2026-12-22) and use LINQ, which EF Core turns into SQL. Raw SQL is the exception, used only where we can name the need: a query LINQ cannot express, a measured slow query, or a write that must be one atomic step (for example reducing stock without overselling). Use the interpolated `FromSql($"...")` and `ExecuteSql($"...")`, where each `{value}` becomes a parameter; never build the SQL text by joining strings. Raw SQL names tables and columns as EF created them (quoted, for example `"Products"."PriceVnd"`), and a rename in C# will not update it, so each one is a short, commented line in the pull request that adds it. For a result that is not an entity (a report with totals, say) use `Database.SqlQuery<T>($"...")`, which maps raw SQL onto a plain record and parameterises each `{value}` the same way. We do not add Dapper: EF's own calls cover it.
- Text fields are Vietnamese only. The `_en` fields in `content/data/` are not mapped.
- **The tool** is `dotnet ef`, listed in `dotnet-tools.json`; `dotnet tool restore` installs it.
- **The connection string** is the secret `ConnectionStrings:Default`: user secrets in development, the environment elsewhere (written `ConnectionStrings__Default`). It is never in a file of the project.
- **Tests** create a temporary database on that server, fill it with the real migrations and seed, and drop it at the end.

### How EF Core and PostgreSQL talk

EF Core does not hold the data or enforce the rules. It writes SQL at three moments, and PostgreSQL does the rest over an ordinary connection (the Npgsql driver, the counterpart of Node's `pg`):

```
 classes + OnModelCreating  (the "model": what the schema should be)
      │  dotnet ef migrations add: model vs snapshot file (no database needed)
      ▼
 migration file ──► dotnet ef database update ──► SQL: ALTER TABLE ...         (migration time)
 LINQ query     ──► EF translates the expression ──► SELECT ...                (query time)
 changed object ──► SaveChanges diffs the tracked objects ──► INSERT / UPDATE  (save time)
      │
      ▼
 Npgsql (a pooled connection: SQL text + parameters) ──► PostgreSQL runs it and enforces
                                                          NOT NULL, UNIQUE, foreign keys, CHECK
```

Checked on a scratch app (PostgreSQL 18, EF Core 10.0.15): a LINQ lambda reaches EF as data (an expression), and `ToQueryString()` shows the SQL without running it. Constants stay inline in the SQL while variables become parameters. Adding an optional property to a class produced `ADD COLUMN ... nullable` with no database present. Every rule violation we sent (price 0, stock -1, a duplicate slug, a missing category, a 300-character name, a null by raw SQL) was rejected by PostgreSQL with its own error code, not by EF. Two `SaveChanges` calls that each read a stock of 5 and wrote 4 lost an update (5 → 4, not 3), which is why a stock change is an atomic `ExecuteUpdate` or uses a concurrency token.

## 6. Money and expiry

- Price, budget and safe-expiry rules live in **one** service. Nothing else calculates a price.
- `tests/vectors/pricing.json` holds the shared cases. The C# tests load it and must pass every case.
- Prices are whole dong, tax included.

## 7. The hamper, forms and orders

- No accounts. A visitor gets a long-lived cookie with a random token, and the unfinished hamper is a row in PostgreSQL under that token. It survives a restart.
- We do **not** use the framework's session for this. This is the one place we differ from the framework's own tool: its default idle timeout is 20 minutes and its in-memory store is lost when the server restarts.
- An order is identified publicly by an unguessable token, never a counting number. Placing an order is safe to repeat (the Back button must not create a second one).
- Forms carry an anti-forgery token (the form tag helper adds it). A global filter (`AutoValidateAntiforgeryTokenAttribute`, in `Program.cs`) checks it on every POST, PUT, PATCH and DELETE and answers 400 without it; GET and HEAD are not checked, so a GET must never change anything. An action that cannot send the token (a payment callback, later) opts out with `[IgnoreAntiforgeryToken]`. Actions do not repeat `[ValidateAntiForgeryToken]`. A 400 (a form whose token expired, or a value that cannot be read) shows the "Yêu cầu không hợp lệ" page (`HomeController.NotFoundPage`, run again by the status-code middleware), not a blank one. The keys that sign the tokens and the TempData cookie are kept in the database (`DataProtectionKeys`, `PersistKeysToDbContext`, application name `Peekbox`), not in a folder of the container, so a deploy does not invalidate a form that was open.
- A second lock before it (`Security/FetchMetadataCheck.cs`, in `Program.cs`): a POST, PUT, PATCH or DELETE whose `Sec-Fetch-Site` is not `same-origin` or `none`, or (when that header is missing) whose `Origin` does not name this host, is a 403 with a short text. A request with neither header passes to the anti-forgery check, so a payment callback (which sends neither, and opts out of the token) is not blocked. GET, HEAD and OPTIONS are never checked, so a link from another site still works.
- Forms are always checked on the server. **Exception to the framework's way (decision 2026-11-17):** the checks are plain C# in one class per form (`CheckoutCheck`, `BuilderLimits`), not data annotations, because the messages repeat what the visitor typed ("Bạn đã nhập 9 chữ số"), which an attribute cannot say, and `asp-for` would print English text. A value that cannot be bound at all (a quantity of "abc", a payment that is not one of ours) is refused with a 400 for every address by one global filter (`RefuseUnboundValuesFilter`), before any action runs (decision 2026-11-21). The browser's own checks (`required`) are a hint only.

## 8. Language

- **Vietnamese only.** Text is written in the views and shared partials, and `<html lang="vi">` is fixed. The exception is a page with a content file in `content/` (the home page: `data/home.json`; also the blog, About and the legal texts): its text is only in that file, is read once at start (section 4, `Content/`), and the view prints it from the view model. A change to that text needs a restart.
- Item, category, campaign and blog text is one Vietnamese field each.
- Text used in more than one place lives in one shared place (a partial or a constant). Never type the same text twice, and never put HTML inside a text constant.
- English is not planned. Adding it later would mean moving any text still written in the views into data files.

## 9. Rules that carry over from Bloomy

- **Strict content security policy:** the server sends the header. No inline scripts, no inline styles, no `onclick="..."` or `onchange="..."`. Use CSS classes and script files. Some framework sample code uses inline handlers: copy the idea, not that line.
- **One source for each value** (a setting, a constant, a shared partial). Never repeat a hardcoded value.
- **Encoding:** Razor HTML-encodes `@` expressions by default, but only for HTML. Never use `Html.Raw` or `HtmlString` on text from visitors or data. Never put such text inside JavaScript or into a URL path: pass it in a `data-` attribute or as a query value. (Microsoft docs: Razor syntax, "Expression encoding"; preventing cross-site scripting.)
- Colours and sizes come from `tokens.css`. Our design wins over the template's Bootstrap, which is removed.
- Small pull requests, and say what you did not test.

## 10. Settings, and what is left open

**Left open (2026-12-05):** a ZaloPay application of Peekbox's own (staging and production use the sandbox), real photos, prices and brands, and how the project is run for the lecturer.
- **Deployment settings** (decided 2026-11-20). Each is an environment variable, written `A__B` for `A:B`:
  - `ConnectionStrings__Default`: the database. The app turns GSS encryption off in it and keeps at most 30 connections unless it names a pool size (`Data/ConnectionSettings.cs`).
  - `ForwardedHeaders__Hops`: how many proxies are in front of the app (0, the default, believes no `X-Forwarded-*` header; staging is 2: nginx, then cloudflared). The app must then be reachable only through the proxy, because the callers are not checked. It makes the rate limits count per visitor and the hamper cookie `Secure`.
  - `AllowedHosts`: the host names, separated by `;`. Include `localhost` when a container health check calls the app on its own address.
  - `Site__BaseUrl`: the public address, `https://shop.example` with no path. The shared link, its preview and the link in the confirmation email are built from it; empty, they are built from the Host header of the request (right only when the proxy passes it on). A value that is not an http or https address without a path stops the app at start.
  - `Email__LogBody`: `true` writes the confirmation email's text, with the buyer's name and address, to the log (the stand-in); off by default, on in Development.
  - `Email__Mode`: `log` (the default, the stand-in: nothing leaves the server) or `send` (through Resend's HTTP API). It fails closed: only the exact word `send`, with both of the next two set, sends; anything else logs, and the start-up warning says which setting is missing.
    - `Email__ResendApiKey`: Resend's API key (a secret, from the vault, never from a file in the repository). It is never written to a log or an error.
    - `Email__From`: the sender, `Peekbox <orders@peekbox.example>`, an address on a domain verified in Resend (DNS records, set up in Resend's dashboard).
    - `Email__ShopNotificationTo`: optional; the shop's address for a plain-text notice of each new order (with what the buyer typed). Empty: no notice.
  - `Payment__Mode`: `StandIn` (default; no money moves and a ZaloPay order is marked paid at once) or `ZaloPay` (real payments against ZaloPay's sandbox). In `ZaloPay` mode the site does not start unless all of these are set, and a message names each one that is wrong, never its value:
    - `ZaloPay__Endpoint`: ZaloPay's API address, an `https://host` with no path (the sandbox is `https://sb-openapi.zalopay.vn`).
    - `ZaloPay__AppId` (a number), `ZaloPay__Key1`, `ZaloPay__Key2`: our app's id and its two keys (secrets, from the environment or the vault, never from a file in the repository). Key1 signs what we send, Key2 checks what ZaloPay sends us.
    - `Site__BaseUrl`: needed as well, and not localhost, because ZaloPay's callback address (`<Site__BaseUrl>/api/payments/zalopay/ipn`) is built from it. ZaloPay's servers call it from outside, so it must be reachable without a login. Where something in front asks for one (Cloudflare Access, a toggle on staging), the site still confirms a payment itself with `/v2/query` (the order page's "Tôi đã thanh toán", the admin's check, and the unpaid-order timer), but a blocked callback means the order is marked paid only when someone asks.
  - `Payment__UnpaidHoldMinutes` (default 30, from 5 to 1440): in ZaloPay mode, how long an unpaid ZaloPay order is kept (counted from the order or its latest payment link) before it is cancelled and its items go back to stock; also how long ZaloPay keeps the link open.
  - `Banner__Occasion`: the id of the occasion whose season banner shows on the home page and the builder (`tet`, `valentine`, `phu-nu`, `trung-thu`, `20-11` or `giang-sinh`); empty, the default, shows none. A value that is not an occasion stops the app at start. The line itself is the occasion's `banner` in `content/data/hampers.json`. This is the starting value: once the Owner has saved the Settings page (wave 3), the saved choice wins.
  - `Shop__Phone`, `Shop__Email`, `Shop__Address`, `Shop__SupportHours`, `Shop__ZaloUrl`: the contact details in the footer, the "Cần giúp?" line and the 404 page. `appsettings.json` has made-up demo values (like Bloomy's); the site refuses to start if one is empty. Once the Owner has saved the admin Settings page (wave 3), the saved values win over these variables; they are then only the starting values.
  - `Demo__Enabled`: `true` on a copy people only look at: the checkout shows "Đây là bản xem thử" and takes no order; everything else works.
  - `Admin__OwnerUserName`, `Admin__OwnerPassword`, `Admin__OwnerDisplayName`: the first admin owner, made at start only while there is no admin user at all (decision 2026-11-22). All three or none: some of them stops the app at start, and so does a password the rules refuse (10 characters at least). None is a warning in the log and nobody can sign in. Once the owner exists they are ignored and the password variable can be removed. **Staging needs them set once, or no one can sign in to the admin.** The password is a secret: never in a file of the repository.
  - `Admin__TotpKey` (optional, a secret): 32 random bytes in base64 (`openssl rand -base64 32`). It encrypts the Owner's authenticator secret in the database (AES-GCM, tied to the person). **Without it the 2-step code cannot be turned on and nothing else changes.** With it, an Owner turns the 2-step code on in the account page. A person who has it on cannot sign in while the key is missing (a missing key never lets anyone past the second step), so **once someone has turned it on, never remove or change the key** without turning their code off first (an Owner can, in Users). A value that is not 32 bytes of base64 stops the app at start; the message names the setting, never the value. Never in a file of the repository.
  - `DataProtection__CertificatePfx`, `DataProtection__CertificatePassword` (optional, secrets): a certificate with its RSA private key as a PKCS #12 file in base64, and its password. It encrypts the data-protection keys stored in the database, which make the admin's sign-in cookie. Both or neither; one that cannot be opened stops the start and the migration bundle, naming the setting. The start-up log says which is in use. Keys already stored stay as they are until their rows are removed (`docs/backup-and-restore.md`).
  - `RateLimits__AdminLoginFailuresPer15Minutes`: how many wrong sign-ins one address may make per 15 minutes (10 in `appsettings.json`); good sign-ins do not count. At most 2 tries are checked at once and 10 wait (`Services/RateLimits.cs`); passwords have 220,000 PBKDF2 iterations.
  - `GET` or `HEAD /healthz`: 200 `ok` when the database answers, else 503.
- Decided since: the rate limits (orders, order lookups, new hampers, discount-code tries and failed admin sign-ins, each per 15 minutes per address; the counts are in `appsettings.json` and `docs/api-contract.md`). `RateLimits` uses the framework's own limiter (`System.Threading.RateLimiting`), called from the controllers so a refused request still gets its page with a Vietnamese note.

## 11. Checked, and not checked yet

### Checked on 2026-11-13 (scratch apps, PostgreSQL 18, .NET SDK 10.0.113 on Fedora 45)

- **The policy header in MVC** is a middleware that adds it to every response, and `SecurityHeaderTests` check it on a page, on a 404 and on a static file. The build, the tests and the app all run on Fedora 45 with SDK 10.0.113.
- **The framework's browser-side validation scripts under our policy.** With jQuery 3.7.1, jquery-validation 1.22.1 and jquery-validation-unobtrusive 4.0.0, served from our own site under the strict policy, headless Chromium showed the Vietnamese messages on an invalid form with 0 policy violations and 0 script errors. With jQuery 4.0.0 the same scripts did not validate (one script error, not examined), so use jQuery 3.x if we add them. The `data-val-*` markup in the probe was written by hand, not produced by a tag helper, so a real form is still to be tried.
- **Accent-free search (`unaccent`).** `modelBuilder.HasPostgresExtension("unaccent")` produces a migration that runs `CREATE EXTENSION IF NOT EXISTS unaccent;` (the extension ships with the official PostgreSQL image, no extra install). `EF.Functions.ILike(EF.Functions.Unaccent(p.Name), EF.Functions.Unaccent(pattern))` found "Bánh…" for `banh` and `BANH`, and "Cà phê…" for `ca phe`; `unaccent` also folds `đ`, `ơ`, `ư`, `ă`, `â`, `ê` and `ô`. The SQL is `unaccent(p."Name") ILIKE unaccent(@pattern)`, which cannot use an ordinary index: fine for a catalogue this small.
- **Culture and time zone in a Linux container.** On Fedora `vi-VN` works (`1.234.567 ₫`, "Thứ Sáu, 13 tháng 11, 2026"). In `mcr.microsoft.com/dotnet/runtime:10.0-alpine` the image sets `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true`, so `new CultureInfo("vi-VN")` throws and `Asia/Ho_Chi_Minh` is not found; switching invariant mode off without ICU aborts the process. Installing `icu-libs` and `tzdata` makes the culture exist but with English data (`₫1,234,567` and an English date), a silent error; adding `icu-data-full` gives the right output and the time zone (UTC+7). Any Alpine-based image of ours needs `icu-libs`, `icu-data-full` and `tzdata`, and invariant mode switched off.
- **Reverse proxy headers.** With the client on loopback sending `X-Forwarded-For: 1.2.3.4, 5.6.7.8`, `X-Forwarded-Proto: https` and `X-Forwarded-Host: shop.example.vn`:
  - no middleware: the app sees `127.0.0.1` and `http`, and ignores the headers;
  - `UseForwardedHeaders` with `ForwardedHeaders = XForwardedFor | XForwardedProto`: `5.6.7.8` (the rightmost entry) and `https`;
  - `ForwardLimit = 2` alone: still `5.6.7.8`, because the next hop is read only if the previous one is a trusted proxy; with `5.6.7.8` added to the trusted proxies it gives `1.2.3.4`. So Bloomy's `trust proxy 2` needs both the limit and the trusted proxy addresses;
  - a caller that is not a trusted proxy: the headers are ignored;
  - `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` with no code: applied;
  - the host from `X-Forwarded-Host` is used only when `XForwardedHost` is enabled.
  In .NET 10 `ForwardedHeadersOptions.KnownNetworks` is obsolete (ASPDEPR005); use `KnownIPNetworks`. Peekbox: `ForwardedHeaders:Hops` (section 10) sets `ForwardLimit` and clears both lists, so the number of hops picks the visitor out of the header (`DeploymentTests`).
- **Razor views and analyzers.** Views are compiled under the same rules as C#: in a `.cshtml`, an un-awaited call (CS4014) and a null dereference (CS8602) were build errors and an unused variable (CS0219) a warning. Of four ASP.NET analyzer probes only ASP0019 (`Headers.Add` instead of `Append`) fired, as a warning; ASP0000, ASP0001 and ASP0015 did not fire for our code shapes. CA2254 can be promoted to an error (it caught an interpolated log message); none of these is in the list in section 12.
- **Logging in production.** The `Default: Information` level in `appsettings.json` also prints EF's SQL when the environment is Production (the home page's `SELECT count(*)` appeared). Fixed 2026-11-17: `Microsoft.EntityFrameworkCore.Database.Command` is at `Warning` (`FrameworkDefaultsTests`).
- **The front-end tests port.** The data-shape checks (unique slugs, known category, whole-dong price, image paths, seed equals the file) and the CSS-colour check are C# tests already; the language-key check went away with the English text; `tests/vectors/pricing.json` is run against the pricing code by `PricingVectorsTests`.
- **Defaults changed in Peekbox (M3, 2026-11-16).** (1) Anti-forgery was checked only where asked; the global `AutoValidateAntiforgeryTokenAttribute` filter now returns 400 for any POST without a token, and `[IgnoreAntiforgeryToken]` exempts a callback such as a payment webhook. (2) Dependency-injection scope checks ran only in Development; `UseDefaultServiceProvider(o => { o.ValidateScopes = true; o.ValidateOnBuild = true; })` now makes Production refuse to start on the same mistake instead of quietly sharing one object between requests. Both are tested (`FrameworkDefaultsTests`). **Defaults seen and left as they are:** (3) In a plain `Controller` a failed model binding still runs the action (`id` is 0 and `ModelState.IsValid` is false); check `ModelState.IsValid`, constrain the route (`{id:int}` gives a 404), or use `[ApiController]` on a JSON controller (400 automatically). (4) EF refuses to apply a migration when the model has changes that no migration covers (`PendingModelChangesWarning` is an error in EF 10).
- **Defaults changed after the first review (2026-11-17).** (5) The template's `{controller=Home}/{action=Index}/{id?}` route gave every page more addresses (`/Home/Error` answered 200, `/Track/Index` and `/track/index/123` showed the track page); it is gone, every action has an attribute route, and an action with one is never reached through a conventional route anyway. (6) Default (3) above is now handled where it matters: the actions that would act on a default refuse an unbindable value with a 400. (7) With `MapControllers().WithStaticAssets()` every `~/` address in a view is written with the file's fingerprint (`tokens.rn3hf4q12m.css`). (8) A form with an explicit `action` no longer gets the anti-forgery token by itself: every form says `asp-antiforgery="true"`.

### Not checked yet

- The Arch build (the Arch packages are runtime 10.0.14, our EF packages are pinned at 10.0.15): for the teammate to confirm on Arch.
- The forwarded-header chain through Cloudflare and nginx, on either deployed stack: not checked live.
- A normal index for accent-free search once the catalogue is large (`unaccent` is not an immutable function, so it needs a wrapper before it can be indexed): not tried.

### The images (checked 2026-11-20, Docker 29.10 on Fedora 45)

- `Dockerfile` makes one image, `docker build -t peekbox .`: the site, and the EF migration bundle at `/app/efbundle` (framework-dependent for `linux-musl-x64`: it runs on the site image's own .NET runtime; 34 MB, where a self-contained bundle was 135 MB; decision 2026-11-22). Base images (Node for the script build, the .NET SDK, the ASP.NET runtime, all Alpine) are pinned by tag and digest in the `Dockerfile`, which is the one place the versions are written.
- It runs as the base image's unprivileged `app` user. The site listens on 8080. The image is 308 MB on disk and about 88 MB compressed (two images, 262 and 269 MB, about 151 MB compressed, before the bundle moved in); the site used 95 MiB after start and a few requests, under a 256 MB limit (not a load test).
- **Alpine has what we use**, each seen in a running container: `wget` (busybox, for a health check), ICU and tzdata after `apk add icu-libs icu-data-full tzdata` with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false` (the home page shows `300.000đ – 10 triệu`, and `Asia/Ho_Chi_Minh` gives +0700), and `krb5-libs` (without it the database driver prints "Cannot load library libgssapi_krb5.so.2" on every connection).
- **The migration bundle** is run from the same image, `docker run --entrypoint /app/efbundle`, and reads `ConnectionStrings__Default` like the site (it starts the app's own host, which is why the image holds `appsettings.json`, `Content/` and `Seed/`). The deployment runs it before the site starts and waits for it to finish. It creates and updates the tables and fills only EMPTY tables; a second run says "No migrations were applied".
- **A health check inside the container must call `localhost`**, not `127.0.0.1`: `AllowedHosts` names the site and `localhost`, so `wget http://127.0.0.1:8080/healthz` gets a 400.
- CI builds this image, checks it and publishes it from `main`, tagged with the first 12 characters of the commit, never `latest`; it deploys nothing. What each check does is in section 15.1.
- Seen and not investigated: the site exits with code 139 (not 134) when the connection string is missing; the check only needs a non-zero code.

## 12. Writing C#: the compiler and habits

The compiler and the analyzers are there so that we do not meet surprises later. `Directory.Build.props` turns the warnings that mean wrong behaviour into build errors (a possible null, a call not awaited, a blocking call inside async code, a switch that misses a case, code that cannot run, SQL built from strings, and the others listed there). Every other warning stays a warning, and we keep the build at zero warnings, so a new one is always about the last change.

- **Read each warning as a code review and fix its cause.** If a warning must stay, suppress it narrowly: a `#pragma warning disable` for that one ID, with the reason on the line above.
- **Obsolete APIs** (`CS0618`, `SYSLIB####`): a security-related one is fixed at once; the others are migrated on our schedule, usually in the pull request that upgrades the package.
- **Null:** make a property `required`, or use `?? throw`. The `!` operator needs a written reason. In a `switch` over an enum, avoid a catch-all `_` arm, so that a new member is flagged.
- **async all the way:** `await` every call, never `.Result`, `.Wait()` or `Thread.Sleep`. With EF always use the `...Async` methods (`ToListAsync`, `CountAsync`, `FirstOrDefaultAsync`). No rule catches a synchronous EF call inside an async method, so this one is a habit.
- **CancellationToken:** a controller action takes a `CancellationToken` and passes it to EF's async calls.
- **Not found is normal:** use `FirstOrDefaultAsync` and answer `NotFound()` for a null, never `First` and a catch.
- **Rethrow with `throw;`**, never `throw ex;`.
- **Order tokens and anything secret** come from `RandomNumberGenerator`, not `Random`. Do not use `MD5` or `SHA1` for security.
- **Logging** uses named placeholders (`log.LogInformation("Order {Id}", id)`), not interpolated strings.
- **Records** for data we pass on and do not change (view models); **classes** for EF entities; **`sealed`** on types not meant to be inherited.
- **A singleton is shared by every request at the same time.** Register one (`AddSingleton`) only if it is read-only (a record, `IReadOnlyList`, no setters that code calls later) and it does not take a scoped service such as the `DbContext`. Anything that changes per visitor or per request is scoped, not a singleton. The home page text is the example: a record read once at start.

**How we found out (so the rules are not just rules).** Each of these was run, not read:
- **Null:** the strict list makes a possible null a build error, in a `.cshtml` view as well as in `.cs` files. A property without `required` or a check stops the build instead of failing on a visitor.
- **async:** an un-awaited call swallows its exception; the request still answers 200 and the error appears nowhere. That is why `CS4014` is an error.
- **Synchronous EF in a test fixture:** `MigrateAsync()` throws when the context has no `UseAsyncSeeding`, so the fixture keeps `Migrate()` with one narrow `#pragma` and a reason.
- **Lost update:** two requests that read a stock of 5 and each write 4 leave 4 (should be 3). `ExecuteUpdate` with `SET "Stock" = "Stock" - 1 WHERE … AND "Stock" >= 1` changed one row, then zero. That is why a stock change is a raw or set-based update.
- **SQL from strings:** `EF1002` flags SQL built from a joined or interpolated string passed to the unsafe methods, and it is a build error here; the interpolated `FromSql($"…")` makes each `{value}` a parameter instead.

## 13. Components and code (C4 levels 3 and 4)

Level 3 is drawn once for the whole app (below), then once per area (13.1 to 13.5). Level 4, the code, is drawn only where it helps to read the rest: the data (13.7) and the states of an order (13.8), with the browser's scripts between (13.6). An arrow means "uses", taken from constructor parameters, `Program.cs` and imports. To keep the pictures readable, small static helpers (labels, input parsing, fees) and the clock are left out.

```mermaid
flowchart TB
    subgraph web ["Peekbox app [ASP.NET Core 10]"]
        direction TB
        mw["<b>Request pipeline</b><br/>[Program.cs, Security/]<br/>13.1"]:::component
        shop["<b>Shop controllers</b><br/>[Controllers/]<br/>Home, Builder, Items, Occasions, Hampers, Cart,<br/>Checkout, Orders, Track, Blog, Pages, Payments"]:::component
        adminc["<b>Admin controllers</b><br/>[Controllers/Admin/]<br/>One per screen, every one but the sign-in behind a role"]:::component
        views["<b>Razor views, view components, view models</b><br/>[Views/, ViewComponents/, Models/]<br/>Draw what they are given, compute no money"]:::component
        rules["<b>Shop services</b><br/>[Services/]<br/>13.2 and 13.5"]:::component
        pay["<b>Payment and email</b><br/>[Services/ZaloPay/, Services/Email/]<br/>13.3"]:::component
        admins["<b>Admin services</b><br/>[Services/Admin*.cs, Security/Admin/]<br/>13.4"]:::component
        content["<b>Content</b><br/>[Content/]<br/>Text from content/, read once at start"]:::component
        data["<b>Data</b><br/>[Data/]<br/>PeekboxDbContext, entities, seed"]:::component
    end
    dbc[("<b>PostgreSQL</b>")]:::container
    mw --> shop
    mw --> adminc
    shop --> views
    adminc --> views
    shop --> rules
    shop --> pay
    shop --> content
    adminc --> admins
    adminc --> pay
    rules --> data
    pay --> data
    admins --> data
    data -->|"SQL"| dbc
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

- **A controller asks, a service decides.** Controllers bind the request, call a service and pick a view or a redirect; no controller uses the database context and a view never multiplies a price (`SeamsTests.No_view_calculates_money`). A line total is `Pricing.LineVnd`, the one place a price is worked out (section 6).

### 13.1 The request pipeline

In the order `Program.cs` adds them. The two filters run inside MVC, after routing has chosen an action.

```mermaid
flowchart TB
    req["Request"] --> fwd["<b>Forwarded headers</b><br/>only when ForwardedHeaders:Hops is above 0"]:::component
    fwd --> err["<b>Error page</b> (not in Development)<br/>and <b>status-code pages</b>: re-run /not-found"]:::component
    err --> hdr["<b>Response headers</b><br/>CSP, Referrer-Policy, nosniff, Permissions-Policy,<br/>private caching for HTML that set none"]:::component
    hdr --> fm["<b>FetchMetadataCheck</b><br/>403 for a change from another site"]:::component
    fm --> route["<b>Routing</b>"]:::component
    route --> auth["<b>Authentication and authorization</b><br/>sign-in cookie, role read from the database,<br/>a policy per admin screen"]:::component
    auth --> static["<b>Static files</b>, health, robots, sitemap"]:::component
    auth --> af["<b>Anti-forgery filter</b><br/>400 for a POST without the token"]:::component
    af --> bind["<b>RefuseUnboundValuesFilter</b><br/>400 for a value that cannot be bound"]:::component
    bind --> action["Controller action"]:::component
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

| Who | Policy | Screens |
|---|---|---|
| Owner, Manager, Staff | `AdminAnyStaff` (the base controller) | orders, delivery sheet, items, account |
| Owner, Manager | `AdminManagerUp` | CSV import and export, delivery limits, campaigns, coupons, reviews, stats |
| Owner | `AdminOwnerOnly` | users, settings, audit log, the 2-step code |

`AdminGuardTests` fails for an admin action that has no rule.

### 13.2 Building and ordering a hamper

```mermaid
flowchart TB
    bc["<b>BuilderController</b><br/>budget, date, items,<br/>packaging, review"]:::component
    cc["<b>CartController</b><br/>cart, coupon, ward fee"]:::component
    co["<b>CheckoutController</b><br/>order, sold out"]:::component
    hs["<b>HamperService</b><br/>the visitor's box; the budget cap<br/>holds under a lock per hamper"]:::component
    cat["<b>ItemCatalog</b><br/>search, filters, sort, paging"]:::component
    cap["<b>DeliveryCapacity</b><br/>full and closed days"]:::component
    os["<b>OrderService</b><br/>the one place an order is written"]:::component
    rep["<b>Replacements</b><br/>for a sold-out item"]:::component
    pr["<b>Pricing</b> (static)<br/>money, expiry, budget"]:::component
    lim["<b>BuilderLimits</b><br/>today, earliest day, margin"]:::component
    db[("<b>PostgreSQL</b>")]:::container
    bc --> hs
    bc --> cat
    bc --> cap
    cc --> hs
    cc --> os
    co --> hs
    co --> os
    co --> cap
    co --> rep
    os --> hs
    os --> cap
    hs --> pr
    hs --> lim
    hs --> db
    cat --> db
    cap --> db
    os --> db
    rep --> db
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

- **The hamper is found by a cookie** (`HamperCookie`), and `HamperRetention` deletes a row 30 days after its cookie has run out.
- **Two requests for one box take turns.** Adding an item or choosing a packaging takes a PostgreSQL advisory lock named after the hamper (`HamperService.LockAsync`).
- **Placing an order is one transaction** (`OrderService.PlaceAsync`): claim the hamper, price it again, lock the delivery day, take a coupon use, take the stock in product id order, save the order. Any refusal rolls all of it back.

### 13.3 Payment, email and background work

```mermaid
flowchart TB
    co["<b>CheckoutController</b>"]:::component
    oc["<b>OrdersController</b><br/>order page, retry, cash, verify"]:::component
    pc["<b>PaymentsController</b><br/>ZaloPay's callback"]:::component
    zp["<b>ZaloPayPayments</b><br/>start, confirm, callback, mark paid"]:::component
    gw["<b>ZaloPayClient</b> (IZaloPayGateway)<br/>and ZaloPaySigner"]:::component
    ml["<b>OrderMailer</b><br/>and OrderEmail"]:::component
    snd["<b>IEmailSender</b><br/>ResendEmailSender or LogEmailSender"]:::component
    exp["<b>UnpaidOrderExpiry</b><br/>every minute"]:::component
    cxl["<b>OrderCancelling</b><br/>stock and coupon use come back"]:::component
    purge["<b>HamperPurgeService</b><br/>daily"]:::component
    load["<b>SettingsLoader, AdminBootstrap</b><br/>at start: saved settings, first owner"]:::component
    z["<b>ZaloPay</b>"]:::ext
    r["<b>Resend</b>"]:::ext
    db[("<b>PostgreSQL</b>")]:::container
    co --> zp
    oc --> zp
    pc --> zp
    co --> ml
    zp --> gw
    gw --> z
    ml --> snd
    snd --> r
    exp --> zp
    exp --> cxl
    zp --> db
    cxl --> db
    exp --> db
    purge --> db
    load --> db
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

- **Payment and email are chosen at start** by `Payment:Mode` and `Email:Mode` (`Program.cs`). `IEmailSender` has a real implementation and a stand-in; `IZaloPayGateway` has one and is registered only in ZaloPay mode (in StandIn mode a ZaloPay order is marked paid at once). A mode that cannot be honest (a key missing) logs a start-up warning and, for ZaloPay, refuses to start (`StartupWarnings.cs`, `PaymentSettings.cs`).
- **The background work runs inside the one process**, so it stops with it and catches up at the next start.

### 13.4 The admin

```mermaid
flowchart TB
    subgraph signin ["Sign-in"]
        sc["<b>AdminSignIn, AdminTwoStep,<br/>AdminAccount controllers</b>"]:::component
        id["<b>ASP.NET Core Identity</b><br/>SignInManager, UserManager"]:::component
        lock["<b>AdminLockout, AdminTotp,<br/>RateLimits, AdminCookieEvents</b>"]:::component
    end
    subgraph screens ["Screens"]
        sold["<b>Orders, items, CSV, delivery sheet</b><br/>AdminOrders, AdminItems,<br/>AdminItemsCsv, DeliverySheet"]:::component
        shopset["<b>Campaigns, coupons, delivery limits, settings</b><br/>AdminCampaigns, AdminCoupons,<br/>AdminDeliveryRules, AdminSettings"]:::component
        people["<b>Reviews, stats, users, audit log</b><br/>AdminReviews, AdminStats,<br/>AdminUsers, AdminAudit"]:::component
    end
    store["<b>SettingsStore</b><br/>the saved values, held in memory"]:::component
    cxl["<b>OrderCancelling</b>"]:::component
    zp["<b>ZaloPayPayments</b>"]:::component
    db[("<b>PostgreSQL</b>")]:::container
    sc --> id
    sc --> lock
    id --> db
    lock --> db
    sold --> cxl
    sold --> zp
    sold --> db
    shopset --> store
    shopset --> db
    people --> db
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

A change made in the admin writes one line to the audit log (`AdminAudit`). A save of the settings, a campaign or a delivery rule also updates `SettingsStore`, so the shop's pages change without a restart.

### 13.5 Reading pages: catalogue and content

```mermaid
flowchart LR
    home["<b>HomeController</b>"]:::component
    occ["<b>Occasions, Hampers controllers</b>"]:::component
    items["<b>ItemsController</b>"]:::component
    pages["<b>Blog, Pages controllers</b>"]:::component
    ready["<b>ReadyHampers</b><br/>and OccasionDates"]:::component
    rev["<b>Reviews</b>"]:::component
    cat["<b>ItemCatalog</b>"]:::component
    files["<b>Content records</b><br/>home, occasions, blog,<br/>about, legal"]:::component
    db[("<b>PostgreSQL</b>")]:::container
    home --> ready
    home --> rev
    home --> files
    occ --> ready
    occ --> files
    items --> cat
    items --> rev
    pages --> files
    ready --> db
    rev --> db
    cat --> db
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

Text that lives in files is read once at start and is read-only; a change to it needs a restart. The shop's phone, email, address and hours are in the database once an Owner has saved the Settings screen; until then the `Shop__*` variables are used.

### 13.6 In the browser

One script per page that needs one, plus `layout.ts` (theme, menu) on every page; shared parts are in `Scripts/lib/`. Pages without a row here work with `layout.ts` alone.

| Script | Pages | Uses from `lib/` |
|---|---|---|
| `builder.ts` | builder, step 2 | `page`, `swap`, `busy`, `rows`, `edges`, `suggest`, `search-pin`, `phone-hints`, `box-say`, `box-undo`, `box-packaging` |
| `builder-budget.ts` | builder, step 1 | `budget-date` |
| `cart-fee.ts`, `checkout.ts` | cart, checkout | `page`, `busy` |
| `occasion.ts`, `hamper.ts`, `home.ts` | occasion, ready hamper, home | `rows`, `edges`, `page` |
| `share.ts` | item, order | `toast` |
| `recent.ts` | item | none |
| `admin-filters.ts`, `admin-toast.ts`, `vi-dates.ts` | admin | `page`, `toast` |

### 13.7 Code level: the data

The tables of the shop (`Data/PeekboxDbContext.cs`). Left out: the other Identity tables, `DataProtectionKeys`, `DailyCounters`, the single rows `ShopSettings` and `DeliveryRules`, `DeliveryDays` and `Campaigns`.

```mermaid
erDiagram
    Category ||--o{ Product : has
    Product ||--o{ HamperItem : "is in"
    Hamper ||--o{ HamperItem : holds
    Packaging |o--o{ Hamper : "wraps"
    Hamper |o--o| Order : becomes
    Order ||--|{ OrderItem : "copies lines"
    Product ||--o{ OrderItem : "was sold as"
    Ward ||--o{ Order : "delivered to"
    Order ||--o{ Review : allows
    Product ||--o{ Review : "is about"
    Occasion }o--o{ ReadyHamper : shows
    ReadyHamper ||--|{ ReadyHamperItem : lists
    Product ||--o{ ReadyHamperItem : "is in"
    Packaging ||--o{ ReadyHamper : "wraps"
    ReadyHamper |o--o{ Hamper : "started"
    AdminUsers ||--o{ AdminRecoveryCodes : has
    AdminUsers }o--o{ AdminRoles : has
```

- **An order keeps its own copy** of names, prices, the ward and the packaging, so a later change to the catalogue does not rewrite it. A coupon is copied as its code, not linked.
- **The database enforces what must never be wrong:** stock is not negative, a total equals its parts, one hamper makes at most one order, one review per item per order.

### 13.8 Code level: the states of an order

Delivery and payment move separately (`Data/OrderEnums.cs`).

```mermaid
stateDiagram-v2
    direction LR
    [*] --> New
    New --> Preparing
    Preparing --> Delivering
    Delivering --> Delivered
    New --> Cancelled
    Preparing --> Cancelled
    Delivering --> Cancelled
    Delivered --> [*]
    Cancelled --> [*]
```

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Pending : cash, or ZaloPay waiting
    [*] --> Paid : stand-in
    [*] --> Failed : stand-in set to fail
    Pending --> Paid : ZaloPay says paid
    Pending --> Failed : link not created
    Failed --> Pending : new attempt, or switch to cash
    Failed --> Paid : ZaloPay says paid, or stand-in retry
    Paid --> Refunded : admin, cancelled orders only
```

Staff move delivery one step at a time (`Services/AdminOrders.cs`); a cancel is possible before Delivered. A ZaloPay payment can arrive after the order was cancelled: it is still recorded as Paid, and the admin's orders screen counts it as a refund to make.

## 14. Four journeys

### 14.1 Putting an item in the box

```mermaid
sequenceDiagram
    actor Shopper
    participant Page as Builder page (builder.ts)
    participant Ctl as BuilderController
    participant Hs as HamperService
    participant Pr as Pricing
    participant Db as PostgreSQL
    Shopper->>Page: presses + on a card
    Page->>Ctl: POST /builder/quantity (form, anti-forgery token)
    Ctl->>Hs: SetQuantityAsync(hamper, slug, quantity)
    Hs->>Pr: StatusOf: stock, expiry against the delivery date, budget left
    alt allowed, or going down
        Hs->>Db: insert or update the HamperItems row
        Note over Hs,Db: two requests adding the same new item at once: the second insert hits the key, the code looks again and applies once more
    else refused (sold out, too soon, over budget)
        Hs-->>Ctl: the reason
    end
    Ctl-->>Page: 302 back to the builder
    Page->>Ctl: GET the builder page (fetchPage, 10 s limit)
    Page-->>Shopper: swaps the changed parts, says it in a toast
```

The page works without the script: the same form posts and the browser follows the redirect. The script asks for the same page and swaps the parts that changed, and an older answer never overwrites a newer one (`Scripts/lib/page.ts`, `ScriptTests`). The rules are in `Services/HamperService.cs` and `Services/Pricing.cs`, with the shared cases in `tests/vectors/pricing.json`.

### 14.2 Placing an order, paying, and the email

```mermaid
sequenceDiagram
    actor Shopper
    participant Ctl as CheckoutController
    participant Os as OrderService
    participant Db as PostgreSQL
    participant Zp as ZaloPayPayments
    participant Z as ZaloPay
    participant Ml as OrderMailer
    Shopper->>Ctl: POST /checkout (name, phone, ward, address, window, payment)
    Ctl->>Ctl: CheckoutCheck: every value, on the server
    Ctl->>Os: PlaceAsync(hamper token, request)
    Os->>Db: take stock: SET Stock = Stock - n WHERE Stock >= n (all or nothing)
    Os->>Db: save the order and its lines, link the hamper to it
    alt an item sold out meanwhile
        Os-->>Ctl: SoldOut
        Ctl-->>Shopper: 302 /checkout/soldout
    else placed
        Os-->>Ctl: the order's token
        Ctl->>Ml: SendConfirmationAsync (a failure is logged, never fails the order)
        alt ZaloPay mode and the shopper chose ZaloPay
            Ctl->>Zp: StartAsync
            Zp->>Z: create a payment with a fresh attempt id (signed, key 1)
            alt ZaloPay answers with a link
                Z-->>Zp: the pay link
                Ctl-->>Shopper: 302 /orders/{token}, which shows the link
            else not reachable or refused
                Ctl-->>Shopper: 302 /orders/{token}/payment (retry or cash)
            end
        else cash
            Ctl-->>Shopper: 302 /orders/{token}
        end
    end
```

The order is saved first and paid second, so a failed or abandoned payment never loses it (`docs/decisions.md`, 2026-11-30). The stock update is one statement per item with `Stock >= quantity` in the `WHERE`, so two orders for the last one cannot both win: on the published build, 12 buyers of the last item made 1 order and left stock at 0 (the third review, `docs/repo-review.md`). The same checkout posted 10 times at once made one order. The buyer's email is optional; the confirmation carries no text the buyer typed (`Services/Email/OrderEmail.cs`).

### 14.3 The payment, told twice, and the unpaid hold

```mermaid
sequenceDiagram
    participant Z as ZaloPay
    participant Pc as PaymentsController
    participant Oc as OrdersController
    participant Zp as ZaloPayPayments
    participant Db as PostgreSQL
    participant T as UnpaidOrderExpiry (every minute)
    actor Shopper
    Z->>Pc: POST /api/payments/zalopay/ipn (data, mac)
    Pc->>Zp: HandleCallbackAsync
    Zp->>Zp: check mac with key 2, constant time, before reading anything
    alt valid and the order is still waiting
        Zp->>Db: mark paid (only if still Pending)
        Zp-->>Z: return_code 1
    else valid, a repeat
        Zp-->>Z: return_code 1 (nothing changes)
    else bad signature
        Zp-->>Z: return_code -1
    end
    Shopper->>Oc: "Tôi đã thanh toán"
    Oc->>Zp: ConfirmAsync: asks ZaloPay /v2/query, marks paid only on what it says
    T->>Db: unpaid ZaloPay orders older than the hold
    T->>Zp: ask ZaloPay once more, then cancel and give the stock back
```

The callback needs no login and no anti-forgery token, so the signature is the only proof (`Controllers/PaymentsController.cs`). Because the site can also ask ZaloPay itself, a callback that never arrives does not strand a paid order. The attempt id is `yymmdd_pk<orderId>_<milliseconds>`; the `pk` mark lets the callback recognise a Peekbox order, because Peekbox shares Bloomy's ZaloPay sandbox application and the callback address must tell the two shops' payments apart (`docs/decisions.md`, 2026-12-01).

### 14.4 An admin cancels an order

```mermaid
sequenceDiagram
    actor Staff
    participant Ctl as AdminOrdersController
    participant Cn as OrderCancelling
    participant Db as PostgreSQL
    participant Au as AdminAudit
    Staff->>Ctl: POST the new status "Đã huỷ" (sign-in, role, anti-forgery)
    Ctl->>Cn: cancel while New, Preparing or Delivering
    Cn->>Db: status to Cancelled, stock back to the items, in one step
    Cn-->>Ctl: done, or "not allowed from this status"
    Ctl->>Au: one audit line: who, what, which order
    Ctl-->>Staff: back to the order with a toast
    Note over Staff,Db: a paid ZaloPay order: the money is returned in ZaloPay's portal, the admin then records "đã hoàn tiền"
```

## 15. Where it runs

Host names, addresses and ports are not written here (this repository is public); they are in the private infrastructure repository.

```mermaid
flowchart LR
    subgraph device ["A visitor's device [a browser]"]
        b["<b>Pages and scripts</b>"]:::container
    end
    cf["<b>Cloudflare</b><br/>[Tunnel]<br/>TLS and the front door"]:::ext
    subgraph sh ["Staging host [a virtual machine]"]
        direction TB
        sng["<b>nginx</b><br/>[reverse proxy]"]:::ext
        app["<b>App</b><br/>[the Peekbox image]"]:::container
        mig["<b>Migrate</b><br/>[one-shot: /app/efbundle]"]:::container
        pg[("<b>PostgreSQL 19</b>")]:::container
    end
    subgraph ph ["Production host [another virtual machine]"]
        direction TB
        png["<b>nginx</b><br/>[reverse proxy]"]:::ext
        papp["<b>App</b><br/>[the Peekbox image]"]:::container
        pmig["<b>Migrate</b><br/>[one-shot: /app/efbundle]"]:::container
        ppg[("<b>PostgreSQL 19</b>")]:::container
        dump["<b>Backup timer</b><br/>[a dump every 6 hours]"]:::ext
    end
    bk["<b>Backup machines</b><br/>[pull and copy the dumps]"]:::ext
    gh["<b>GitHub</b><br/>[CI builds the image, the registry holds it by digest]"]:::ext
    b -->|"HTTPS"| cf
    cf -->|"HTTP, X-Forwarded-For and -Proto"| sng
    cf -->|"HTTP"| png
    sng --> app
    png --> papp
    app -->|"SQL"| pg
    papp -->|"SQL"| ppg
    mig -->|"migrations"| pg
    pmig -->|"migrations"| ppg
    dump --> ppg
    bk -->|"pull"| dump
    gh -.->|"a green build of main deploys itself"| app
    gh -.->|"promoted by hand from staging's pins"| papp
    classDef person fill:#08427b,stroke:#052e56,color:#fff
    classDef ext fill:#999,stroke:#6b6b6b,color:#fff
    classDef container fill:#438dd5,stroke:#2e6295,color:#fff
    classDef component fill:#85bbf0,stroke:#5d82a8,color:#000
```

**Staging** deploys itself from `main`, is open to anyone and marked `noindex` (a login in front can be switched on), writes its emails to the log instead of sending them, and has no database dump. **Production** is public, is promoted by hand from staging's pins (so it can be behind `main`), sends email through Resend, and is dumped every 6 hours, with copies pulled to a second machine and on to another site. Payment on both is ZaloPay's sandbox.

- **One image** from the `Dockerfile` holds the site and the migration bundle. The bundle runs before each start and the app does not migrate itself (section 11, "The images"). The image carries the commit and build time as labels and in the start-up log line (`Services/BuildInfo.cs`); `/healthz` answers `ok` and nothing else.
- **CI** builds, tests and publishes the image (section 15.1).
- **Everything environment-specific is configuration** (section 10): the connection string, the public address, `ForwardedHeaders__Hops` (2 on both stacks), the payment and email modes and keys, the first admin. The repository holds none of it.

### 15.1 CI

Three workflows in `.github/workflows/`. Builds and tests run here: push a branch and open a draft pull request.

| Workflow (file) | Runs on | What it does |
|---|---|---|
| `tests` (`test.yml`) | pull requests, `main` | TypeScript check, script tests, `dotnet test` against PostgreSQL. Its job, `test`, is the one check `main` requires. |
| `images` (`images.yml`) | pull requests and `main`, unless only documents changed; by hand | Builds the image, scans it, runs the bundle twice, smoke-tests the container, runs the upgrade test. Only `main` publishes. |
| `codeql` (`codeql.yml`; default setup off) | pull requests, `main`, weekly | CodeQL for Actions, C# and the scripts. |

`images` does not wait for `tests`, and a branch need not be up to date before it merges, so `main` can break from two changes that each passed.

**The scan.** Trivy, pinned in `.github/pins/Dockerfile`; read its security advisories before taking an update. A HIGH or CRITICAL vulnerability that has a fix fails the run, so nothing is published. Take the fix if there is one to take. If it cannot be taken yet, add an entry to `.trivyignore.yaml` with the reason and an `expired_at` date; after that date it blocks again.

**The upgrade test** (`tools/upgrade-check.sh`, `tools/order-check.mjs`). A rollback puts the previous image back and does not undo a migration, so the previous image must work on the new schema. On a fresh database the previous version writes an order, this build migrates, reads it and writes, and then the previous bundle and site run on the new schema, read, order and clear a box. It does this for production's image and for the last image published from `main`, and prints `upgrade tested: <new tag> from: <production tag>`.

- Production's version comes from the repository variables `PROD_TAG` and `PROD_APP_DIGEST`, set by the release to production. Without them the step fails.
- When it fails on the schema, change the schema in two releases: add first, remove once production no longer uses the old one.
- The same script drives the old and the new site, so a form's fields are added, not renamed. Admin pages and ZaloPay are not exercised.
- To test a published build again after production has moved: run `images` by hand with its 12-character tag. It pulls the published images and builds and pushes nothing.

**The digest line.** A push to `main` prints `ghcr.io/quaint666/peekbox@sha256:...` once in the run log, and the deployment reads it. Do not change its shape, and do not print another one: previous images are pulled quietly.

**Updates.** Dependabot proposes updates weekly for Actions, NuGet, npm and Docker. Each tool version is written once: the scanner and the test database in `.github/pins/Dockerfile`, Node in the root `Dockerfile`, and `tools/pin.sh` reads them. New majors are done by hand.

## 16. Why this and not that

- **16.1 Server-rendered pages, a little TypeScript.** The server makes the pages and the scripts only add behaviour, so every action works without one. The lecturer asked for an ASP.NET MVC backend (2026-11-11, from the project notes `[stated]`); *why not a single-page app: not recorded beyond "use what the framework provides before inventing our own way" (the principle at the top).*
  - **This is a choice about Peekbox, not a limit of MVC.** A shop's screens change mostly because of what the visitor just did, and prices, stock and budget must come from the server anyway. So a form and a fresh page are enough, and a script only saves the reload.
  - **It would not suit every app.** In a chat, for example, other people change the screen while you watch, so the browser has to hold state and keep it up to date.
  - **The builder is the one page that could justify more.** It has many quick changes on one screen and by far the largest script. It stays as it is for now. Look again, for the builder only, if it needs to respond faster than a round trip (dragging things around), holds choices the server does not need until the end, or keeps breaking on focus, scroll or out-of-order answers when parts of the page are swapped. Other pages are forms and lists, and need no such change.
- **16.2 EF Core in the services, no repository layer.** A second layer over EF would only rename its methods; raw SQL is allowed where a write must be one atomic step (section 5; stock is the example).
- **16.3 Our own cookie and a database row for the unfinished hamper, not the framework's session.** The session's idle time is 20 minutes and its in-memory store dies with the process; a hamper has to survive a restart (section 7).
- **16.4 An order is public by an unguessable token, never a counting number.** The number on the page (`PEEK000123`) is for people and opens nothing by itself; tracking asks for it with the sender's phone and answers one message for any mismatch (section 7, `docs/api-contract.md`).
- **16.5 Form checks in plain C#, not data annotations (2026-11-17).** The messages repeat what the visitor typed, which an attribute cannot say (section 7). A value that cannot be bound at all is a 400 everywhere, by one filter.
- **16.6 Every action names its own route (2026-11-17).** The template's default route gave every page extra addresses; `RoutesTests` and `RequestMapTests` list them all (section 2).
- **16.7 ZaloPay: save the order first, pay second, and confirm by asking (2026-11-30).** A payment that fails does not lose the order, and a callback that never comes does not strand a paid one, because the site can ask `/v2/query` itself (section 10, journey 14.3). *Why the sandbox for good: it follows Bloomy; the owner chose it.*
- **16.8 Email through Resend's HTTP API, fail-closed (2026-12-01).** Only the exact mode `send` with a key and a sender sends; anything else logs. The buyer's email is optional and carries no text the buyer typed; a failure is logged and the order stands (section 10).
- **16.9 The admin is Identity used as a library with our own pages (2026-11-22).** Three roles, read from the database on every request so a changed role counts at once; the 2-step code needs `Admin__TotpKey` and encrypts the secret at rest with it.
- **16.10 Settings saved in the admin win over the environment (wave 3).** The Owner edits the shop's contact details without a deploy; the variables are only the starting values.
- **16.11 Migrations run as a bundle before the start, not when the app starts (2026-11-22).** The docs advise against running them at start-up; the bundle is 34 MB because it runs on the site image's own .NET (section 11).
- **16.12 A strict content security policy, no inline script or style.** A rule that came from Bloomy; the tests fail for an inline style or handler (`SeamsTests`).
- **16.13 Data Protection keys live in the database.** A deploy used to make every open form fail with a blank 400 because the keys were in the container; a restored database now brings them back (`docs/backup-and-restore.md`). Since 2026-12-05 they are encrypted with a certificate when one is set (`DataProtection__Certificate*`), so a copy of the database alone cannot make a sign-in cookie. *It does not protect against someone on the host, where the certificate and the database sit together.*

## 17. What this design does not give

- **High availability.** One app process, one database, one node. A restart ends open requests; the unpaid-order timer and the clean-up stop with it and catch up at the next start. Production can be moved by hand to a standby from the last database dump (rehearsed, never used for real); orders placed after that dump are not on the standby.
- **Limits that hold across processes.** The rate limits and the in-memory caches belong to one process `[inferred: RateLimits uses the framework's in-memory limiter]`; a second app instance would count separately.
- **A payment in the real world.** ZaloPay is the sandbox only; no money has moved. A refund is bookkeeping in ZaloPay's portal, recorded by an admin, not an API call.
- **Delivery guarantees for email.** One attempt with an 8-second limit, logged on failure, never retried; the order page and the track page are the real record.
- **Accounts, a second language, a gallery of photos.** No customer accounts; Vietnamese only; one photo per item (the gallery, F62, waits for real photos).
- **Real content.** The 125 items, their prices, stock and photos are samples; the 25 brands are invented (`content/README.md`).
- **A load test.** Query counts have ceilings (`QueryCountTests`; the builder's, 20, is the highest), and the number must not grow with the box; no test has measured throughput.
- **An index for accent-free search.** `unaccent` is not immutable, so the search scans; fine for 125 items (section 11).
- **A full recovery drill.** Production dumps have passed a restore test into a scratch database; a restore into the live production stack has not been tried, and staging has no database dump (`docs/backup-and-restore.md`).

