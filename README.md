# Peekbox

A web app for building a gift hamper for Tết, Valentine, 8/3 (Women's Day), Trung thu (Mid-Autumn), 20/11 (Teachers' Day) and Giáng sinh (Christmas).

The customer sets a budget first, then picks items. Every item shows its brand, weight, origin and expiry date, and the total is calculated by the server. An item that would expire before the delivery date cannot be ordered.

**Status:** the shop and the admin are built (waves 1 to 6, December 2026), and staging and production run on the homelab (staging deploys itself from `main`, production is promoted by hand; payment on both is ZaloPay's sandbox). The shop: home, the occasion pages with ready hampers, the builder with item pages, packaging and review, the cart with the delivery fee, checkout with a real order, payment through ZaloPay (sandbox) or cash, the order page (calendar file, order again, cancel), order tracking, About, the blog, terms and privacy, and a real confirmation email (Resend). The admin: orders, delivery sheet, items with CSV, delivery limits, campaigns, coupons, reviews, stats, users, settings, the audit log and a 2-step code. One ASP.NET Core MVC app with Razor views and PostgreSQL, in Vietnamese only, with 125 sample items under 25 invented brands (prices, stock and photos are samples). Left: real content and a ZaloPay application of Peekbox's own. `docs/architecture.md` says how it fits together; `docs/frontend-plan.md`, section 6, has the milestones.

## Where to look

- [`docs/project-pipeline.md`](docs/project-pipeline.md): how we build, step by step.
- [`docs/decisions.md`](docs/decisions.md): what we decided and why.
- [`docs/functions.md`](docs/functions.md), [`docs/sitemap.md`](docs/sitemap.md), [`docs/use-cases.md`](docs/use-cases.md): what the site does, its pages, and who does what with it.
- [`docs/architecture.md`](docs/architecture.md): how the app is put together.
- [`docs/frontend-plan.md`](docs/frontend-plan.md): how the pages are built and reviewed (the rules every page follows).
- [`docs/api-contract.md`](docs/api-contract.md): the shared rules and every address with its methods.
- [`docs/repo-review.md`](docs/repo-review.md): the prompt for a full repository review, and what each run found.
- [`design/`](design/README.md): the screen mockups and design notes. Start with `design/mockups/customer/`.
- [`content/`](content/README.md): blog posts, terms and privacy text, and sample product data.
- [`src/Peekbox.Web/wwwroot/images/`](src/Peekbox.Web/wwwroot/images/): product photos, packaging, the hero, the blog pictures and the logo.
- [`CONTRIBUTING.md`](CONTRIBUTING.md): how to propose a change (no installs needed).

## Run it

The site and the tests need a PostgreSQL server (version 19, as deployed). `docs/frontend-plan.md`, section 2, lists what to install and how to set PostgreSQL up without Docker. With Docker, from the project folder:

```
docker run -d --name peekbox-pg -p 127.0.0.1:5434:5432 -e POSTGRES_USER=peekbox -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=peekbox postgres:19   # once; after a restart: docker start peekbox-pg
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5434;Database=peekbox;Username=peekbox;Password=dev" --project src/Peekbox.Web   # once
dotnet tool restore                                    # once: the EF Core command line tool
(cd src/Peekbox.Web && npm install && npm run build)   # compiles the TypeScript to wwwroot/js
dotnet ef database update --project src/Peekbox.Web    # creates the tables and the 125 sample items; again after a pull that changes the database (the seed fills only empty tables, so new sample content needs `dotnet ef database drop` first)
# A database made before 2026-11-17 needs "dotnet ef database drop --project src/Peekbox.Web" once first: the migrations were squashed into one.
dotnet test                                            # builds everything, then runs the checks
(cd src/Peekbox.Web && npm test)                       # the tests of the browser scripts (vitest and jsdom)
dotnet run --project src/Peekbox.Web                   # starts the site; the address is printed
```

Run `npm run build` in `src/Peekbox.Web` after you change a `.ts` file (or `npm run watch` to do it on every save).

Two checks you run on purpose (Node 22 or later, no package to install; they are not part of `dotnet test` or CI):

```
node tools/cross-browser-check.mjs http://localhost:5090 --shots tools/shots   # the pages in real Firefox and WebKit at 1440, 390 and 360 px (needs the site running in Development; pictures go to the ignored folder tools/shots)
node tools/smoke-check.mjs https://the-site --header "X-Forwarded-Proto: https"   # after a deploy: health, pages, headers, cookies, the cross-site refusal (see the top of the file for staging)
```

## License

[MIT](LICENSE).
