# Peekbox
A budget-first gift hamper shop. ASP.NET Core 10 MVC with Razor views, PostgreSQL 19 through EF Core 10, plain CSS, strict TypeScript compiled with `tsc` (no framework). Page text is Vietnamese; code, docs and chat are English.

## Local setup
See `README.md`. `dotnet test` needs `ConnectionStrings__Default` pointing at a PostgreSQL 19 server, and `npm ci && npm run build` in `src/Peekbox.Web` first.

## Rules
- This repo is public: no secrets, hostnames, IPs, home-lab details or real people's data in any file or commit.
- The page rules are `docs/frontend-plan.md` section 4 (18 numbered rules, including PR size); the server rules are in `docs/architecture.md`. Read them before changing a view, a style, a script or a service. They are not copied here: one source.
- Every environment-specific value (connection string, keys, base URL) comes from configuration.
- Small, clear parts: before adding to a long file, ask what the new thing owns and give that its own file (a script, a stylesheet, a service). Before writing a block a second time, make it one function, partial or helper. This holds for tests too: use `Visitor`, `PeekboxFixture` and `TestDates`, not a private copy.
- No direct edits to `main`: one branch and one pull request per change, with a type label and a "Checked:" paragraph (what was and was not checked).
- A decision is one line in `docs/decisions.md`. A decision that replaces an earlier one marks the old line "(Replaced on DATE: ...)", so the file states what is true now. If two open PRs would each add a line, the second rebases on the first.

## Tests
- A bug fix starts with a test that fails because of that bug.
- See a new test fail: break the behaviour on purpose.
- A new test checks what a visitor sees (words, redirects, status codes), not class names or internal state.
- Cover the refusal too: a bad value, a second tap, a request twice at once.
- Same result every run: no real clock (`TestDates`), no dependence on test order.
- After a change run the full suites in CI (push the branch, open a draft pull request); small single checks may run locally.
