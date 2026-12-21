# Full repository review (prompt)

A prompt for a whole-repository review of the front end, written after the first one (2026-11-17, end of M3) so the next
one checks the same things the same way. "Front end" here includes the server code the pages need (controllers,
services, the order saved in the database). Run it at the end of the front end, and again before the first deployment.
Paste everything below the line to the assistant, in a session started in this repository.

**Covered since the first run:** the admin (sign-in, roles, the 2-step code), payment (the ZaloPay callback and its signature),
email, orders and stock, and the deployment items below. **Not built, so not covered:** the gallery (F62, it waits for real
photos), real photos and prices. Production runs since December 2026: area 12 covers it.

---

Review the whole Peekbox repository: the code, the tests, the docs, the content pack and the mockups. Do not only look
for syntax errors. The goal is a clean base for the next phase and habits worth keeping. Report first; change nothing
until the owner approves. Then fix in small batches, one commit each, each shown as a diff before it is committed.

## What to look for

**The owner's list**
- Dangling or unneeded things: unused CSS classes, files nothing references, packages nothing uses, tests or exemptions
  for code that is gone, local leftovers outside git.
- Readability, scalability and maintainability: files that do too much, names that mislead, comments that no longer
  match the code.
- Long-term browser compatibility: every HTML, CSS and script feature in use, checked against current support data
  (web-features / Baseline, MDN), not from memory, with what happens on a browser that lacks it.
- Implicit paths and implicit behaviour: anything that works by default instead of by intent. Examples found before: a
  form without an `action` (it posts to the current address), a catch-all route that gave every page a second address, a
  value that fails to bind and silently becomes 0, a fetch with no timeout, an error page that answers 200 when opened
  directly.
- Inconsistency between the repository, the docs and the mockups: paths, routes, milestone rows, decisions, and every
  place the built page departs from its mockup without a note in `design/design-notes.md`.
- Anything long or convoluted that reinvents what the framework or the platform already does.
- One source per value: an address, a text, a number or a colour that is written in more than one place, or a pattern
  copied instead of shared (a helper, a partial, a token, a component class).

**Seventeen areas** (the generic checklist, adapted to this stack: ASP.NET Core MVC, Razor views, plain TypeScript modules,
CSS with tokens; there is no React, no bundler and no Tailwind)
1. **Architecture and design.** Controllers stay thin and the rules live in `Services/` (once). Views compute nothing,
   least of all money. Every address is in `SiteLinks` and every action names its own route. State: the hamper cookie
   and the database only; scripts hold no state that the server does not also have. Folder and naming conventions match
   `docs/architecture.md` section 4.
2. **Performance.** Image sizes against the sizes shown (`srcset` where it pays), lazy loading below the fold only,
   width and height on every image (no layout shift), fonts, fingerprinted static files and their cache headers in
   Production, the number of queries per page (look for a query inside a loop).
3. **Accessibility and semantic HTML.** Landmarks, one `h1`, labels and accessible names. Check names in the
   accessibility tree in both themes: a hidden element's text is not read. Focus after every action that changes the
   page, keyboard use (Tab, Enter, Escape, the arrow keys on menus), contrast in both themes, `prefers-reduced-motion`.
4. **Responsive layout and CSS.** 390, 768, 900, 1024, 1100 and 1440 px, light and dark: horizontal overflow, text that
   wraps where it should not (count text lines with a Range, not element heights), sticky elements. Hard-coded sizes and
   colours outside `tokens.css`, repeated declarations, z-index values, breakpoints.
5. **Error handling and edge cases.** Empty, error, too-many-tries and sold-out states. Timeouts and stale answers in
   every background request (an older answer must not overwrite a newer one, and the server must receive the requests in
   the order the visitor made them). Validation on the server for every value, with the browser's checks as a hint only.
   What a hand-made request can do: a NUL in a cookie, in the query string or in a form; the same request twice at the
   same moment; a method the address does not take (405, and HEAD); a value that cannot be bound, in a form and in an
   address. Run these as Production, where an exception is a status and not an exception thrown into the test.
6. **Security and good practice.** No `Html.Raw` and no `innerHTML`, the content security policy, the anti-forgery
   token on every POST, the cross-site check before it (`FetchMetadataCheck`), every cookie a Secure `__Host-` cookie,
   secret tokens, rate limits, what the logs contain in Production (no buyer's name, address or phone), no `any` and no
   unchecked type assertions in TypeScript, the analyzer and compiler settings in `Directory.Build.props`.
7. **Repository, docs and mockups.** README, `docs/*`, `content/README.md`, `design/README.md` and
   `design/design-notes.md` against what is built; the sitemap against the real routes; `docs/frontend-plan.md` milestone
   rows against the F-numbers actually built.
8. **Security scanning and dependencies.** Open code-scanning alerts (CodeQL runs from `.github/workflows/codeql.yml`; the
   repository's default setup is off), vulnerable NuGet or npm packages, workflow actions
   pinned by commit. Dependabot covers every package system in use (Actions, NuGet, npm, Docker); its ignore rules match
   `docs/decisions.md`; digest pins still update.
9. **The browser floor.** The oldest supported browser is in `docs/decisions.md` (2026-11-21, iOS raised 2026-11-30); check every feature in use
   against it with `@mdn/browser-compat-data` and `web-features`, and say what a browser below it sees.
10. **Errors the page throws.** Open every page in Chromium, Firefox and WebKit and read the console and `pageerror`
    events: a script error on a form or a view transition is a finding even when nothing looks wrong. Also stop the
    database and open a page with a hamper cookie: the error page must still show, with its code.
11. **Test runner and warnings.** The tests run on the current runner without suppressed warnings; each test that passes
    without the code it tests is a finding (break the code on purpose).
12. **What runs where.** `docs/backup-and-restore.md` against the homelab's runbook (`~/ansible-homelab/docs/peekbox_operations_runbook.md`,
    read-only): staging's and production's settings (production is public; its dumps and a restore), the start-up warnings the log prints, what a restore brings back. A doc that disagrees
    with the homelab is reported, not silently edited.

13. **Orders, stock and payment races.** From the published build, with 8 to 30 requests at once (a 429 spoils a race: raise the
    rate limits for the run): the same checkout posted 10 times makes one order; 12 buyers of the last item make one order, the
    rest get the sold-out page, and stock never goes below 0; 16 adds of one item all answer and leave one line; the ZaloPay
    callback twice for one payment (`ZaloPayIpnTests` in the test host). Read the log afterwards: a race the code handles should
    not print an error with a stack trace.
14. **The database.** Every filter and order a query uses against the indexes that exist (`pg_indexes` on a migrated database);
    every migration applied to an empty database and to one at the step before, with orders in it (row counts and the data
    the migration touches checked before and after, a second run changes nothing); EF warnings in the log.
15. **What a response gives away.** The order page and the calendar file hold no phone number or address that the visitor did not
    type in the same request; a lookup that fails gives one message for every mismatch; the log holds no buyer's name, phone
    or address in Production (`Email:LogBody` is the one opt-in).
16. **Contrast and names, measured.** The text colour against the real background of every text element, in both themes, from the
    computed styles (4.5 to 1, 3 to 1 for large text; text over a photo needs a look at the picture); the accessibility tree of
    every page in Chromium (`Accessibility.getFullAXTree`) has no button, link or field without a name.
17. **A clean clone.** `git clone`, then the README's commands, builds with no warning (`dotnet build`, `npm ci`, `npm run check`).

**Deployment items** (keep listing them until they are fixed): forwarded headers (`ForwardedHeaders__Hops` matches the
proxies in front, staging 2; without it the app sees plain http and its form pages fail), `Site__BaseUrl`, `AllowedHosts`,
a health endpoint, the log level and what the logs contain, the data-protection keys (in the database), migrations before
start, a restore that has been run.

## How to check (evidence, not memory)

- Search before claiming: every CSS class against the views and scripts, every file in `wwwroot/` and `content/`
  against its users, every package against its use, every repeated literal (`grep -rn`).
- Run the app in Production mode (connection string from an environment variable) and probe it with `curl`: addresses
  the app should not answer, `/error` opened directly, a 404 body, cache headers, whether SQL reaches the log. **Probe the
  published build, not `dotnet run`:** `dotnet publish -c Release -o <scratch>` and `dotnet Peekbox.Web.dll` is the
  Dockerfile's artifact. From the Debug build, a request with `Accept-Encoding: gzip` for any static file got an empty `200`
  (every script failed in the browser), and a wrong method gave 404 where the published build gives 405 (the 404 is explained in the batch 6 note below; the empty gzip I did not trace, but it
  appeared only in the unpublished build). Ask for each important address with the methods GET, HEAD, POST and PUT, and once with `Accept-Encoding: gzip, br`.
- **Test the engines the site is built for, not only Chromium.** Firefox: BiDi on a headed Firefox under `xvfb-run` (a
  headless Firefox answers `(hover: hover)` false, so every hover rule is skipped); the pointer moves with
  `input.performActions`. WebKit: MiniBrowser under WebKitWebDriver with `LIBGL_ALWAYS_SOFTWARE=1` only: with
  `WEBKIT_DISABLE_DMABUF_RENDERER=1` or disabled compositing the web process crashed on a view transition (the site was
  fine). Move the pointer with WebDriver actions. Read the same computed value in all three (the transform of a card, the
  `background-size` of a header link 80 ms and 580 ms after the pointer arrives).
- **One container for all three engines (from 2026-12-21, on Linux Mint 27 / Ubuntu 26.04).** The image
  `mcr.microsoft.com/playwright:v1.66.0-resolute` holds Chromium, Firefox and WebKit (`/ms-playwright`) but not the `playwright`
  npm package: install `playwright@1.66.0` in a scratch folder and mount it. Run `docker run --rm --network host --ipc=host`, one
  container per engine in parallel (the whole sweep took about 6 minutes). Serve the published build on http and on
  `https://localhost` (a dev certificate through `Kestrel__Certificates__Default__Path`): every cookie is a Secure `__Host-` cookie
  and WebKit drops one over http. The context needs `ignoreHTTPSErrors: true`. No Xvfb, no WebKitWebDriver, no sudo. Playwright's
  WebKit is its own build, not Safari. Make the box over HTTP with the context's own request object, so the cookie lives in the
  browser. A visually hidden radio or a closed phone sheet cannot be clicked: click the label, and open the sheet first. Check the
  harness itself: run it on the code from before a fix and see it report the difference (it did for the 860 px finding).
- Support claims come from data: `npm pack web-features` (the package behind Baseline) has the status and the first
  version of every feature; look the feature up, do not recall it.
- Headless Chromium has no hover device, so every `:hover` rule is silently off in a screenshot: start it with
  `--blink-settings=primaryHoverType=2,availableHoverTypes=2,primaryPointerType=4,availablePointerTypes=4` (headless
  Firefox has none either, so hover stays unverified there). A screenshot `clip` is in page coordinates, so on a scrolled
  page leave it out (the viewport is captured). Scroll with `behavior: 'instant'` between steps: a smooth scroll still
  running swallows the next click or jump and looks like a bug.
- A sweep beats a few pages: every page type at 390, 768, 900, 1024, 1100 and 1440 px, both themes, reading overflow,
  `h1` count, duplicate ids, broken images, console, CSP and network errors, and the accessibility tree for links and
  buttons with no name (this found carousel dots that are links with no name: `::scroll-marker` shows up there). Measure a
  fixed size (a header height) against its token; a hand-counted 67 px was 68.
- Browsers: headless Chromium over CDP with a private profile, and WebKit through MiniBrowser and WebKitWebDriver. Take
  screenshots at the widths above in both themes, and record console errors, CSP reports and horizontal overflow. Check
  accessible names with `Accessibility.getPartialAXTree`. Use `Fetch.enable` to hold a request: that is how a hung
  server and out-of-order answers are tested. Firefox the same way through WebDriver BiDi, its built-in remote
  protocol (no geckodriver needed): open each page with `browsingContext.create`, or focus and Space do not work.
- For every fix, a test that fails without it: break the code on purpose and confirm a check fails. A break that no
  test catches is a finding of its own. Check that the break is the one you meant: `false && A || B` still runs `B`, and
  a test that passes with the fix removed was not testing it (a race needs eight requests at once, not two). Never stop a
  process by name (`pkill -f` also matches the shell that runs it, and other people's windows): stop the PIDs you started.
- Mark every claim `[verified]` (seen in real output in this session), `[inferred]` (reasoned, not seen) or
  `[stated]` (the owner said so). Say plainly what was not checked.

## What the report looks like

1. **Summary.** An overall score out of 10 and the top 3 fixes, plus what must happen before any deployment.
2. **Findings by area** (the seventeen above). For each: the severity (Critical / Warning / Suggestion), the file and
   line, the problem, the evidence, and the corrected code.
3. **Order of work.** Numbered batches, each one commit, smallest risk first: dead code, then bugs, then one source per
   value, then CSS, then docs, then deployment.
4. **Decisions for the owner.** Anything that deletes content, changes a public address, or changes how the project
   is run.
5. **Good habits** the project does not have yet.

## Checked in the first review (2026-11-17): confirm they still hold

- Every action has an attribute route from `SiteLinks`, and `RoutesTests` lists every address exactly once.
- Every form has an explicit `action` and `asp-antiforgery="true"`, and the well-formed check confirms each form posts to
  an address the app answers.
- Values that cannot be bound are refused with a 400 (`ModelState.IsValid`) wherever a default would act.
- The background requests go through `Scripts/lib/page.ts` (10 s timeout); the packaging saves are sent one at a time.
- The logo link carries its own name (`aria-label`); both logo images have `alt=""` and width and height.
- `/error` answers only after an exception; EF's SQL is at Warning in `appsettings.json`.
- One source per value: the hamper cookie (`HamperCookie`), the token check (`SecretToken.IsWellFormed`), `ReturnTo`,
  `Anchors`, `_SupportLine`, one Vietnam "today" in the tests (`TestDates`), one test client (`fixture.Client()`).
- CSS: sizes, layers and colours only from `tokens.css`, `.meta` and `.alert` shared, every CSS class used (`SeamsTests`).
- Docs: README, sitemap, architecture, frontend plan, API contract, content and design READMEs match what is built;
  the mockup departures are listed in `design/design-notes.md`.
- Still open after the first review: the deployment items, browser compatibility of the Popover API ("Xóa hộp", the
  review summary) checked against current data, and the M3 pages in Firefox (through WebDriver BiDi). The second review
  closed the last two (below).

## Found in the second review (2026-11-21): confirm they stay fixed

Run on 2026-11-21 by the assistant with the owner, on the code after PR #73. Each fix has a test; its name or file is
in brackets. Score 8/10: the base was sound, and the defects were in what a hand-made request can do.

- A hamper cookie of `a%00b`, or `?q=%00`, made Postgres refuse the query and every page a 500. A token is now accepted
  only if written as `SecretToken.New` writes it, and a control character in the search is a space
  (`HandMadeRequestTests`).
- Two requests that add (or remove) the same item at the same moment gave a 500 for the second: the key of
  `HamperItems`, and a delete of a row already gone. `SetQuantityAsync` looks again from the database (`Several_adds…`,
  `Several_removals…`).
- A value that cannot be bound was a default in some actions (`/builder/packaging next=abc`, `/builder?inDate=abc`) and a
  400 in others. One global filter, `RefuseUnboundValuesFilter`, refuses it everywhere (`FrameworkDefaultsTests`).
- `HEAD /healthz` was a 405, which an uptime monitor reads as down.
- CodeQL's three "URL redirection from remote source" alerts were false positives (every address is built from
  `SiteLinks`), but `LocalRedirect` makes the framework itself refuse a non-local address; all 21 redirects use it
  (`Controllers_redirect_with_LocalRedirect_never_with_Redirect`).
- No `nosniff`, no `Permissions-Policy`, a `Server: Kestrel` header, and no cache policy for HTML (every page shows the
  visitor's cart count). Now `SecurityHeaderTests`.
- A 400 was a blank page, and the Data Protection keys lived in a folder of the container, so a deploy made every open
  form fail with that blank 400. The page is friendly (`NotFoundPageTests`) and the keys are in the database
  (`DataProtectionTests`).
- The sticky header and the occasion's budgets bar: `--site-header-height` was 67 px but is 68 (a 1 px line), the chip row
  overflowed the page at 900 px, and the old `scroll-padding-top: 96px` was a guess. `StickyHeaderTests` fails if a bar that
  sticks to the top does not start below the header.
- Built after the review: the carousel dots are named by their occasion and the stand-alone links are 24 px (#78); the
  request map is in `docs/api-contract.md` and `RequestMapTests` keeps it equal to `RoutesTests.Expected`; a POST, PUT,
  DELETE, PATCH, GET or HEAD to an address that does not take it is a 405. Why the test host first said 404 to a GET: an
  unpublished app (the test host, `dotnet run`, `bin/`) has a build manifest, and then `MapStaticAssets` adds a GET/HEAD fallback
  `{**path:file}` (`StaticAssetDevelopmentRuntimeHandler`). The routing method policy sees a GET candidate, so it never
  answers 405, and the `:file` constraint then rejects the address: a 404. `dotnet publish` writes a manifest that is not a
  build manifest, so the image has no fallback. `PeekboxFixture` sets `DisableStaticAssetNotFoundRuntimeFallback` so the
  tests answer like the image; the image smoke step in `images.yml` sends a GET to `/cart/add` and also checks `HEAD /healthz`
  and a gzip'd stylesheet that inflates to the real file).
- Done after batch 7: the occasion "8/3 và 20/10" has one name and one chip on the home page, the header and its own page
  (`HomeContentTests` compares `home.json` and `hampers.json`); the workflow actions are pinned to a commit with the tag in
  a comment (`WorkflowTests`; an update is now a deliberate edit of the SHA; there was no Dependabot then, there is since 2026-11-30).
- Browser scripts now have tests (`src/Peekbox.Web/ScriptTests`, vitest 5 with jsdom 31, `npm test`, a step in `test.yml`):
  the builder's live search (the 250 ms wait, Enter, composing, a newer search cancelling an older one, a failed fetch), the
  background add (one at a time, the plain fallback), the checkout fee swap (a stale answer, a redirect), the header (theme,
  phone menu, Escape), the occasion budget chip, the hamper bar, the rows' arrows and `fetchPage`. Every test was checked by
  breaking the script on purpose. jsdom has no layout and no real hover: sticky bars, scroll positions and CSS stay checked
  in real browsers (see the method notes above). A test file must take the page's listeners off before the next one loads
  (`support.ts` does), or a click would also run the scripts of earlier tests.
- Hamper lifecycle (built after the review): every change of the box writes the cookie again, unfinished hampers not touched for 210 days are deleted once a day, and one address can start 20 new hampers per 15 minutes (`HamperLifecycleTests`).
- Left, decided and not yet built: anonymising orders after 10 years (not needed before 2036).
- Left on purpose: `/about`, `/blog` and `/legal` were linked from the header and footer before they were built and were 404 until M4 (the blog
  came in #74, About and legal in #77); on a phone the sticky header, the builder's steps and the bottom bar leave about 60 % of the screen for the list.
- Browser floor (decision 2026-11-21): the Popover API is Baseline "newly available" since 2025-01-27 and "widely
  available" about 2027-07 (web-features 3.47.0), and the confirm popovers, panels and the toast depend on it with no
  fallback. The floor was Chrome 116, Firefox 125 and Safari 17 (iOS raised to 18.3 on 2026-11-30). `:has()`, `color-mix()`, `text-wrap: balance`,
  `AbortSignal.any` and `AbortSignal.timeout` are widely available; `position-area` and `scroll-marker-group` are behind
  `@supports`; cross-document view transitions are used (`base.css`) and are in Chrome 126, Safari 18.2 and Firefox 162 (web-features
  3.51.0, checked 2026-12-21), so a browser below those simply changes page. (This line said "not in Firefox and not used" until the fourth review.)
- Checked clean: no sideways overflow, one `h1` per page, no duplicate ids, no broken images and no console, CSP or network
  errors on 11 page types at 6 widths in both themes in Chromium; the same 10 pages at 3 widths in Firefox 160 (light)
  and WebKit 2.54 (light); no vulnerable NuGet or npm package; no SQL or personal data in the Production log.

## Found in the third review (2026-12-01): confirm they stay fixed

Run on 2026-12-01 by the assistant with the owner, after wave 6 and before the first deployment, with Gom's prompt alongside
(its checks on indexes, races, contrast and clean clones were added above). The published Release build as Production on a
scratch database, headless Chromium over CDP, Firefox over WebDriver BiDi and WebKit through MiniBrowser. Score 8.5/10: the
core rules held and nothing was a bug; what was found was drift (docs that still said "not built"), one broken rule (money in
three views) and small leftovers. Each fix has a test where a test can show it, named in brackets.

**Held (checked, no change):**
- 21 hand-made requests to wave 5 and 6 addresses (NUL, 5,000-character tokens, `..%2f`, junk values for `cho`, `chon`, `ward`):
  no 500, nothing in the log. The method table matches `docs/api-contract.md` (`RequestMapTests`).
- Races on the published build: the same checkout 10 times, one order; 12 buyers of the last item, one order, 11 sold-out
  answers, stock 0 and never negative; 16 simultaneous adds, all answered.
- `BrandNames` over a database at the step before with 3 orders in it: orders, hampers, products and the stock sum unchanged, 124
  placeholder brands renamed, a typed brand kept, a second run changes nothing (`BrandNamesMigrationTests` covers the same
  SQL).
- No vulnerable or deprecated package in the web project, 0 `npm audit` findings, 0 open CodeQL and Dependabot alerts; no
  warning in EF's log; a clean clone builds with the README's commands.
- Chromium, 15 pages at 1440 and 390 px in both themes: no script error or CSP report (a 404 page logs its own 404, as a browser does), no unnamed button, link
  or field, no duplicate id, no horizontal scroll. Firefox and WebKit: 17 pages at 3 widths, and the item tabs, head tags,
  who-for chips, date buttons, cart fee swap and checkout (15 of 15 in Firefox, 14 of 14 in WebKit). Chromium also ran
  the date buttons (a closed day is disabled and named "đã kín"), checkout, the order page and its calendar file, and "Đặt lại
  hộp này" (the confirm popover opens, focus is on "Giữ hộp của tôi", Escape closes it).
- Contrast, computed from the styles in both themes on 13 pages: no real failure (the white title on the Tết photo sits on a dark
  scrim, and the 404 digits are decorative and `aria-hidden`).

**Found and fixed:**
- Three views multiplied a price by a quantity, against rule 5 of `docs/frontend-plan.md`: a line total is now `Pricing.LineVnd`
  (`SeamsTests.No_view_calculates_money`, #162).
- `/legal` had two `h1` (Terms and Privacy): one hidden `h1`, the texts are `h2` (`AboutLegalPageTests`, #162).
- `AdminUsersController` took a `UserManager` it never read, and CS9113 was not an error: it is now (#162); the staff id was
  parsed in four places and is read in one (`AdminClaims.UserId`); `ZaloPayPayments.Hold`, `OccasionViewModel.BoxHasItems` and
  `content/pages/home.md` were dead and are gone (#162). A first attempt to remove the `DbSet ReadyHamperItems` was wrong: EF
  finds the entity through it, and the test host refused to start (pending model changes), so it stays.
- The tests ran on xunit 2.9.3, which NuGet marks Legacy: now xunit.v3 on Microsoft.Testing.Platform, with 330 xUnit1051 warnings
  fixed (#163).
- Docs that said "not built" for what is built (README, architecture, frontend plan, sitemap, functions, use cases, API contract,
  design notes) and F70 to F78 missing from `docs/functions.md` (this change).

**Left on purpose or for later:**
- A handled race is logged as an error: 16 adds of one new item at once answer 302 and leave one line, but EF logs about 27 failed
  commands (duplicate key on `PK_HamperItems`, SQL state 23505) with stack traces at level `fail`, because the code catches the
  exception and retries (`HamperService.SetQuantityAsync`). Quiet only by an upsert (`INSERT ... ON CONFLICT`); not done, the
  cost is log noise on a double click. (Fixed on 2026-12-21: the hamper's lock makes simultaneous changes wait for each other; 96
  simultaneous adds of one new item left one line each time and logged no failed command.)
- Two scans have no index (`Orders.SenderPhone IN (...)` and `Hampers.UpdatedAt` for the daily clean-up): fine at this size,
  look again when orders pass a few tens of thousands.
- CSS breakpoints are 900 px for the main layout change and a few others for single components (see `design/design-notes.md`).
- `HEAD` on `/admin` and on the calendar file is a 405: both are documented as GET only.
- Not run: real Safari and a real phone's touch; the order-again and date-picker flows in WebKit past page load.

## Found in the fourth review (2026-12-21): confirm they stay fixed

Run on 2026-12-21 by the assistant with the owner, on the code after #196, with Gom's prompt and history alongside: the published
Release build as Production on a throwaway database; races and hand-made requests with a small Node harness; the browser sweep in
the Playwright image (Chromium, Firefox 162, WebKit). Score 8.5/10: the rules held and the defects were a race, a leftover from the
budget change, and drift. Each fix has a test, named in brackets; the commits are one per change.

**Held (checked, no change):**
- 253 hand-made requests (junk values for every query and form field of the builder, the cart, the coupon box and step 1, NUL
  bytes, 6,000-character values, junk cookies, every method on 16 addresses): no 5xx. A `%00` in a path is a 400 on HTTP/1.1 and a
  reset stream on HTTP/2: Kestrel's own, and the proxy speaks HTTP/1.1 to the app.
- A real order (fake name, phone, street, email and card text): none of them in the Production log.
- No vulnerable or deprecated NuGet package, `npm audit` 0, Dependabot on Actions, NuGet, npm and Docker.
- Browser sweep, 222 page loads in each of the three engines (13 pages signed out, 7 with a box, the order page; 390, 768, 880,
  1024 and 1440 px, and 899 and 900 px on the builder's pages; light and dark): no sideways overflow, one `h1`, no duplicate id, no
  broken image, no unnamed visible control, no CSP report, no failed request. In each engine: an add and a packaging change swap in
  with no reload, the choice is still there after a reload, "Hoàn tác" puts a removed line back, and the meter plus the amount
  left equal the budget at every step (310.000 + 190.000, 395.000 + 105.000, 355.000 + 145.000 of 500.000).
- #197 (the occasion pages, merged) and #198 (the hamper page, open) on their own published builds: 60 hand-made requests each
  (junk `ngan-sach` and `hop`, junk forms to `/dip/dung-hop`, every method): no 5xx and no logged error. 80 and 110 page loads per
  engine (five widths, both themes): no overflow, one `h1`, no unnamed control, no CSP report. In each engine a budget chip narrows
  the grid without a reload, a card opens its slip (a dialog on a phone, Escape closes it) and "Chọn hộp này" lands on the builder.

**Found and fixed:**
- Two requests for one box at the same moment both passed the budget cap: 19 of 20 pairs of adds and 20 of 20 pairs of an add and
  a packaging left it over (`BuilderBoxTests.Adds_that_arrive_together…`, `An_add_and_a_packaging_that_arrive_together…`). One lock
  per hamper (`HamperService.LockAsync`), as `OrderService` locks a delivery day.
- The item page's budget bar counted the goods only after the budget began to cover the packaging, while "Còn lại" counted both
  (`ItemPageTests.The_budget_bar_counts_the_packaging…`). Nothing tested a meter at all.
- "Ngân sách … chỉ tính tiền hàng" was still on the checkout page and pinned by `CheckoutTests`; `design-notes.md` and three
  decisions lines said "goods only" with no mark that 2026-12-20 replaced them.
- The review page, the step strip and the start page switched to the phone layout at 860 px while step 2 and the scripts switched
  at 899 px: between 861 and 899 px the review page drew two desktop columns beside step 2's phone bar. Measured in all three
  engines on the old and the new code (`SeamsTests.The_builder_styles_switch_to_the_phone_layout…`).
- Test teardown: `DROP DATABASE` makes the server run an immediate checkpoint and wait for it; behind a 98 s checkpoint it passed
  Npgsql's 30 s limit, and the first timeout left every later database (38 after two runs). Now 300 s, each drop tried
  (`PeekboxFixture.DisposeAsync`).
- Seven private `Visitor` copies in the page tests (one was a copy of another, added in #194) became the shared `Visitor`; the
  script test gaps the split found (the packaging swap, the search pin) were closed by breaking the code on purpose.
- A junk anti-forgery cookie on any form page was logged as an error with a stack trace each time (`AntiforgeryLogTests`).
- `dotnet-ef` was 10.0.15 against EF packages at 10.0.16 (the Dockerfile asks for the tool not to be older); the Dockerfile comment
  still said 10.0.15.
- #197's new tests added two `xUnit2013` warnings (`Assert.Equal(1, ....Count)`), against the rule that the build keeps no warning
  (fixed in part 1 of this review's pull requests: `Assert.Single`).
- `builder.ts` was 806 lines with 27 module-level variables; the toast, undo, packaging, search pin and hints are files of
  their own in `Scripts/lib/` (#197 moved the edge fades there for the occasion page), 494 lines are left.

**Left on purpose or for later:**
- `/dip/{id}` answers 500 for an occasion that has no hampers: `OccasionsController.Index` takes `cards[0]` (#197, the same in #198).
  Checked by deleting one occasion's rows in a throwaway database; all six occasions have 15 to 25 hampers today, and no test
  covers an empty one. What the page should say for none is a decision.
- #197 renamed "Dùng hộp này" to "Chọn hộp này" but the published Tết blog post still tells the visitor to press "Dùng hộp này", and
  `design/design-notes.md` has the old words too.
- #198: the per-line "Hết hàng" badge of the old hamper page is gone (the buy panel still names the sold-out item and turns the
  button off), and four phrases of the hamper view are typed in the view beside the shared texts (`Miễn phí`, `Xem thêm {0} món`,
  `Thu gọn`, `Đã gồm thuế…`). It also conflicts with `main` since #197 was squashed.
- Firefox 162 logs `InvalidStateError: Skipped ViewTransition due to document being hidden` as a script error on a page-to-page
  navigation, in the first Firefox with cross-document view transitions. Mozilla describes it as an expected abort when the
  document hides during a transition; there is no promise of ours to handle, it is console only. Whether the fade shows in Firefox
  was not looked at.
- The floating contact button sits over the first line's bin button on the review page at 880 px at the top of the page.
- `spent = GoodsVnd + CountedPackagingVnd` is worked out in two views (`_BoxPanel`, `_ReviewSlip`) and not by `Pricing`.
- Dependabot never moved `dotnet-tools.json`, possibly because it looks for the manifest in `.config/` and ours is in the root
  (not confirmed).
- Requirement IDs on the tests, as Gom has them, are for another session.
- Not run: real Safari, a real phone's touch, a keyboard walk-through, a screen reader, the signed-in admin screens in a browser
  (only the sign-in page), and the dark theme by eye (measured for overflow and errors, not looked at).

