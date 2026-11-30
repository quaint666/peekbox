// Smoke check of a running Peekbox (staging, or a local Production run): what must hold after a deploy, in about two seconds.
//
//   node tools/smoke-check.mjs <baseUrl> [--header "Name: value"]...        (Node 22 or later; no package)
//
// It only reads, except one POST that must be refused. Exit 0 when every check passes, 1 when one fails, 2 when the site
// does not answer. Run it against a Production start (Development keeps the framework's anti-forgery cookie, so its cookie
// check fails by design). Staging is behind Cloudflare Access: run it on the host against http://127.0.0.1:3003 with
// `--header "X-Forwarded-Proto: https"` (the app only believes the header when ForwardedHeaders__Hops is set), or give
// Access a service token with `--header "CF-Access-Client-Id: ..." --header "CF-Access-Client-Secret: ..."`.
// Not a test of the pages' looks (tools/cross-browser-check.mjs) or of the business rules (dotnet test).

const argv = process.argv.slice(2);
const base = argv.find((a, i) => !a.startsWith("--") && argv[i - 1] !== "--header")?.replace(/\/$/, "");
if (!base) { console.error('usage: node tools/smoke-check.mjs <baseUrl> [--header "Name: value"]...'); process.exit(2); }
const extra = {};
argv.forEach((a, i) => { if (a === "--header" && argv[i + 1]) { const [k, ...v] = argv[i + 1].split(":"); extra[k.trim()] = v.join(":").trim(); } });
const get = (p, init = {}) => fetch(base + p, { redirect: "manual", ...init, headers: { ...extra, ...(init.headers ?? {}) } });

let failed = 0;
const check = (name, ok, detail = "") => { if (!ok) failed++; console.log(`${ok ? "ok  " : "FAIL"}  ${name}${!ok && detail ? " :: " + detail : ""}`); };

let health;
try { health = await get("/healthz"); } catch (e) { console.error(`smoke-check: ${base} does not answer (${e.message})`); process.exit(2); }
check("/healthz is 200 and says ok", health.status === 200 && (await health.text()) === "ok", `status ${health.status}`);

for (const p of ["/", "/builder", "/about", "/blog", "/legal", "/track", "/cart", "/dip/tet", "/items/tra-sen"]) {
  const r = await get(p);
  check(`${p} is 200`, r.status === 200, `status ${r.status}`);
}

const nf = await get("/khong-co-trang-nay");
check("an unknown address is 404", nf.status === 404, `status ${nf.status}`);

const home = await get("/");
check("the security headers are there (CSP, nosniff, referrer policy)", ["content-security-policy", "x-content-type-options", "referrer-policy"].every((h) => home.headers.has(h)));
check("no Server header", !home.headers.has("server"), home.headers.get("server") ?? "");

const builder = await get("/builder");
const cookies = builder.headers.getSetCookie();
check("every cookie is a Secure __Host- cookie with Path=/ and no Domain", cookies.length > 0 && cookies.every((c) => /^__Host-/.test(c) && /;\s*secure/i.test(c) && /;\s*path=\//i.test(c) && !/domain=/i.test(c)), JSON.stringify(cookies.map((c) => c.split("=")[0])));

const cross = await get("/track", { method: "POST", headers: { "Sec-Fetch-Site": "cross-site", "Content-Type": "application/x-www-form-urlencoded" }, body: "" });
check("a POST that says it came from another site is refused (403)", cross.status === 403, `status ${cross.status}`);

const order = await get("/orders/not-a-real-token-0123456789");
check("an order page for a made-up token is 404", order.status === 404, `status ${order.status}`);

console.log(failed === 0 ? "\nall checks passed" : `\n${failed} check(s) failed`);
process.exit(failed ? 1 : 0);
