# Front-end plan

For the teammate who builds the pages, and for the people who review them. How the whole app fits together is in `docs/architecture.md`; read it once.

**Status (2026-12-01):** milestones M0 to M6 are built (the shop in M0 to M5 and the waves after them, the admin in M6); M7, the report, is the lecturer's deliverable. This page is now the rules and the way of working; what each page does is in `docs/functions.md`, and what was decided and why is in `docs/decisions.md`.

## 1. What we are building

The Peekbox website. It is one ASP.NET Core MVC app, and each page is a **Razor view** (HTML with a little C#), styled with plain CSS, with a little TypeScript for small behaviours in the browser. The site is **Vietnamese only**.

- **Tools:** Razor views, plain CSS, strict TypeScript. **Do not add libraries** (including CSS or JavaScript ones) without asking.
- **Look:** the mockups in `design/mockups/` (start with `customer/`). Read `design/design-notes.md` for colours and rules.
- **What each page must do:** `docs/functions.md` (the F-numbers), `docs/use-cases.md`, `docs/sitemap.md`.
- **Decisions already made:** `docs/decisions.md`. If a mockup and that file disagree, ask.

**Who does what.** You build the pages, one small slice at a time. When a page needs data or a rule, a small piece of C# (a controller action, a service) goes in the same pull request, and the owner and the assistant help with it. The base (milestone M0: the project, layout, styles, tests) is written by the owner and the assistant first. The review is there to catch mistakes: nobody expects perfect code.

## 2. Setting up (once)

Install these (you use Linux):

1. **Git.**
2. **The .NET 10 SDK and the ASP.NET Core runtime.** On Arch Linux: `sudo pacman -S dotnet-sdk-10.0 aspnet-runtime-10.0`. On Fedora: `sudo dnf install dotnet-sdk-10.0 aspnetcore-runtime-10.0`. (These are the package names in the official repositories; the exact set is confirmed when M0 is merged, so tell us if a build complains about something missing).
3. **Node 22.22.2 or newer** (24.15 or newer on the 24 line; GitHub uses 26). It builds the TypeScript and runs the script tests.
4. **PostgreSQL**. The deployed site and the tests on GitHub use version 19. Your distribution's default package may be older (on 2026-12-05 Arch and Fedora 45's `postgresql-server` were 18); the Docker command below gives 19 without installing it.

Then clone the project: `git clone https://github.com/quaint666/peekbox.git`.

Then, from the project folder, once:

```
(cd src/Peekbox.Web && npm install && npm run build)   # compiles the TypeScript to wwwroot/js
dotnet tool restore                                    # installs the EF Core command line tool the project lists
```

**PostgreSQL on Fedora, once.** Fedora does not start a server by itself, and it ships the `unaccent` extension (the builder's search needs it) in a separate package, `postgresql-contrib`. On Arch it is part of the `postgresql` package.

```
sudo dnf install postgresql-server postgresql-contrib
sudo postgresql-setup --initdb --unit postgresql
sudo systemctl enable --now postgresql
```

Fedora then allows password logins on `localhost` only after one edit, or the connection fails with an "ident" error. Run `sudo sed -i 's/ident$/scram-sha-256/' /var/lib/pgsql/data/pg_hba.conf` (it changes the `ident` word on the four `host` lines) and `sudo systemctl restart postgresql`. The Fedora documentation says `md5` there; PostgreSQL 18 marks `md5` as deprecated, so we use `scram-sha-256`. Then carry on with the `createuser` lines below.

**The database.** The site and the tests need a PostgreSQL server (start it first; for Arch, the Arch Wiki page "PostgreSQL" explains the one-time setup, and for Fedora the steps are in the paragraph just above) and a login that can create databases: the tests make and drop their own temporary database on the same server, so your own data is never touched. Then:

```
sudo -u postgres createuser --createdb --pwprompt peekbox   # you choose a password
sudo -u postgres createdb --owner peekbox peekbox
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=peekbox;Username=peekbox;Password=YOUR_PASSWORD" --project src/Peekbox.Web
dotnet ef database update --project src/Peekbox.Web         # creates the tables and loads the 125 sample items
```

The password stays on your computer (user secrets) and never goes into a file of the project. With Docker you can replace the first two lines with one command that starts a ready server (use `Port=5434;Password=dev` in the connection string):

```
docker run -d --name peekbox-pg -p 127.0.0.1:5434:5432 -e POSTGRES_USER=peekbox -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=peekbox postgres:19
```

Now you can run the checks and the site:

```
dotnet test                                            # builds the C# and runs its tests
(cd src/Peekbox.Web && npm run check && npm test)      # type-checks and tests the browser scripts
dotnet run --project src/Peekbox.Web                   # starts the site; the address is printed
```

Run `npm run build` again after you change a `.ts` file, or run `npm run watch` in `src/Peekbox.Web` to do it on every save. When someone changes the database model, run `dotnet ef database update --project src/Peekbox.Web` again. **A database made before 2026-11-17** has the six old migrations, which were squashed into one: run `dotnet ef database drop --project src/Peekbox.Web` once, then `update` (the sample data comes back; anything you added by hand does not).

## 3. How the project is organised

The folder layout is in `docs/architecture.md`, section 4. In short, **you work in**, inside `src/Peekbox.Web/`:

- `Views/`: one folder per area, one `.cshtml` file per page. The header and footer are in `Views/Shared/`.
- `wwwroot/css/`: the styles. `tokens.css` has all the design values.
- `Scripts/`: the TypeScript source, compiled to `wwwroot/js/` by `npm run build`.

**You do not edit:** the compiled JavaScript, the database `Migrations/` folder by hand, or `tokens.css` values without asking. The `Controllers/`, `Services/` and `Data/` folders are shared: change them in small steps with the owner and the assistant.

## 4. The rules

Each rule exists because breaking it cost us time in an earlier project (Bloomy), or because the framework works that way. The tests check several of them for you.

1. **No inline styles, no inline scripts, no `onclick="..."` or `onchange="..."`.** The server sends a security policy that blocks them. Use CSS classes and `addEventListener` in a script file. If the console says "Content Security Policy", this is why. Do not weaken the policy.
2. **Never put text from data or from a visitor into HTML by hand.** In views, write `@Model.Name` (Razor encodes it) and never use `Html.Raw` or `HtmlString`. In TypeScript, never use `innerHTML`: use `textContent`. Never put such text inside JavaScript or into a URL path.
3. **One place for each value.** A number, a colour, a name or a piece of text is written once: in a service, a constant, `tokens.css`, a shared partial or the data. If you type the same thing twice, stop and ask.
4. **Shared things are built once.** Header, footer and buttons are in `Views/Shared/`. Never copy them into a page. A style used by two pages goes in `components.css`; a style for one page goes in that page's CSS file.
5. **Money maths only in the pricing service (C#).** Views and TypeScript never calculate a price, total or budget: they show what the server gives.
6. **Data only through controllers and services.** A view never reads the database; it only draws the view model it was given.
7. **To hide something, use the `hidden` attribute.** The rule in `base.css` makes it really hide. Do not remove that rule.
8. **Colours, text sizes and layers come from `tokens.css` variables**, for example `var(--color-text)`, `var(--text-xs)`, `var(--z-bar)`. No hex or `rgba` colours, no typed `font-size` and no z-index number in other files (`SeamsTests` checks). Small grey notes take the `.meta` class and coloured notes the `.alert` class (`components.css`); a page's own class keeps only what differs.
9. **Vietnamese only.** Text is written in the views and shared partials, except a page that has a content file in `content/` (the home page: `data/home.json`; also the blog, About and the legal texts): its text lives only in that file, and the view prints it from the view model. Text used in more than one place lives in one shared place.
10. **Check every page at 1440 px and 390 px wide, in light and dark.**
11. **Do not animate from invisible.** Start at 40% opacity or more, never 0.
12. **Orders: once placed, clear the hamper and disable the button.** The Back button must never place a second order; the server checks this too.
13. **One scroll offset.** `base.css` already has it for `#anchors`. Do not add another.
14. **Small steps.** One pull request, one purpose, about 1,500 changed lines or fewer, not counting images and fonts. Say why in the description if it is more.
15. **Say what you did not test.** In every pull request, honestly.
16. **Use the framework's own way first** (tag helpers, model binding). If you are not sure, ask before inventing your own. The exceptions we chose are written in `docs/architecture.md` (form checks in one class per form, section 7; the rate limiter called from the controller, section 10).
17. **Every address is in `Navigation/SiteLinks.cs`.** An action names its route from there, a form's `action` and a link read the same constant, every form says `asp-antiforgery="true"`, and the ids that addresses jump to are in `Navigation/Anchors.cs`. A new page is added to `RoutesTests` too; the tests check that every form sends to an address the app answers and that every id a script asks for is on a page.
18. **The server owns the state; scripts make it smoother.** Every action works first as a link or a plain form that the server answers. A script may then do it without a reload. Writing lots of script is fine, and this is not a "no JavaScript" rule. What needs a reason is keeping the truth in the browser: raise it first, and write the exception in `docs/decisions.md`. Why: `docs/architecture.md`, 16.1.

## 5. How to build a page

The steps are always:

1. Add the page's address to `SiteLinks` (and to `RoutesTests`), then an action with that route in the area's controller and a view model with exactly what the page needs.
2. Add the view in `Views/<Area>/`, using the shared layout.
3. Put the page's CSS in its own file under `wwwroot/css/`.
4. Add TypeScript only if the page needs behaviour in the browser.
5. Open the matching mockup next to your page and compare.
6. Run the tests. Fix what fails.

## 6. Milestones

One milestone is several small pull requests. "Mockup" paths are inside `design/mockups/`.

| M | What | Functions | Mockups |
|---|---|---|---|
| **M0** | Base, written by the owner and the assistant first: the ASP.NET project, layout with header and footer, the styles, a Home placeholder reading the database, the security-policy header, tests | F01, F03, F04 | `foundations/` |
| **M1** | Home; Builder core: budget, delivery date, search and sort, item cards, add/remove, budget bar, expiry check, sold out, saved hamper | F11, F12, F14, F16, F17, F18 (chips), F19, F20–F25 | `customer/01-home`, `customer/02-builder` |
| **M2** | Item page; Packaging and review; Cart | F26–F28, F33–F37, F39, F40 | `customer/03`, `04`, `05` |
| **M3** | Checkout, Confirmation and order tracking. The order is real: saved in the database. Payment was a stand-in here; ZaloPay came in wave 2 | F41, F42 (the time window), F44, F46–F48, F50, F51, F60 | `customer/06`, `07`, `12`, `states/02`, `07`, `19`, `22` |
| **M4** | About, Blog, Blog post, Legal, 404 | F09, F52–F55 | `customer/08` to `11`, `states/05` |
| **M5** | Extras: campaign banner, contact button, share, toast, back-to-top, resume banner, coupon, time windows, hide prices, loading state, payment-failed page | F05–F08, F10, F13, F29–F32, F38, F42 (the "day is full" message), F43, F45, F49, F61 | `states/`, `dark/` |
| **M6** | Admin. **Not in the first report.** Built in waves 1 to 4: orders, delivery sheet, items and CSV, delivery limits, campaigns, coupons, reviews, stats, users, settings, audit log, 2-step code | F56–F59, F68–F70 | `admin/`, `states/14` to `18` |
| **M7** | The report: screenshots and code excerpts of the pages | — | — |

F02 (language switch) was dropped. F17 and F19 (search and sort) were built with the builder in M1, and F15 (starter hampers) was brought forward from M5 and built after M3 (`docs/decisions.md`, 2026-11-17). Live search suggestions and the live budget bar need browser scripts and come as their own slices after the plain versions work.

**Done means:** the tests pass; the page matches the mockup at 1440 and 390 px in both themes (screenshots in the pull request); it works with the keyboard; the browser console has no errors; and the pull request lists the F-numbers it covers.

## 7. Pull requests and review

1. Make a branch for your slice, commit in small steps, push, and open a pull request. Use the front-end template (`.github/PULL_REQUEST_TEMPLATE/frontend.md`; GitHub offers it when you add `?template=frontend.md` to the new pull request address).
2. Put screenshots next to the mockup: 1440 px and 390 px.
3. The reviewers read the code and run it. They will tell you what to fix, as a list. Fix it on the same branch; the pull request updates by itself.
4. When the owner approves, it is merged as one commit.

**What a reviewer checks:** the build and tests pass; the rules in section 4; no `Html.Raw`, no price maths in a view or in TypeScript; a hard-coded value or colour; text typed twice; the keyboard (Tab, Enter, Escape); the page in both themes and both widths; what the author said they did not test; and that nothing was added that is not in `docs/functions.md`.

## 8. When something goes wrong

| You see | It usually means |
|---|---|
| "Content Security Policy" in the console | An inline style, script or event attribute was used. Use a class and `addEventListener` |
| "Element not found: #something" | The view does not contain that id, or the script runs on the wrong page |
| The site stops at start with "connection string 'Default' is missing", or the tests cannot connect | PostgreSQL is not running, or the user secret from section 2 was not set |
| A style or script change does not show | Hard reload (Ctrl+Shift+R); make sure the TypeScript was rebuilt |

This table grows once the project exists. Ask early: a 5-minute question is cheaper than a day in the wrong direction.

## 9. For the report

The first report covers the front end only. While you build, keep a screenshot of each function working (name the file by its F-number), and the view or script that does the work. The report needs, for each F-number: what it does, a screenshot of it running, and the code excerpt that handles it with a short explanation.

## 10. Not in scope for now

Customer accounts, a second language, changing the framework, and real photos and prices (a content job, not a code job). Payment (ZaloPay), email (Resend) and the admin are built. If something outside this list starts to look useful, raise it first: it is a decision, not a task.
