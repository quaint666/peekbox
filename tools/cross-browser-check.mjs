// Cross-browser check: Firefox and WebKit (Safari's engine) on the pages a customer uses, at a desktop and two phone widths.
// jsdom cannot see CSS or layout, so this is what looks at them in real engines. Taken from Bloomy's tests/cross_browser_check.mjs
// (same drivers, no extra package), with Peekbox's pages.
//
//   node tools/cross-browser-check.mjs [baseUrl] [--only firefox|webkit] [--shots tools/shots]     (from the repo root)
//
// Needs the site running (default http://localhost:5090, `dotnet run --project src/Peekbox.Web` in Development, with the
// local database set up as in the README), Firefox, and for WebKit: MiniBrowser and WebKitWebDriver (webkitgtk6.0),
// xvfb-run and dbus-run-session. It is run on purpose and is not part of `dotnet test` or CI. It only loads pages, except
// that Firefox saves a budget in the builder (one hamper row in the database you point it at: use a local one).
// `--shots tools/shots` writes a picture per page; that folder is in .gitignore.
//
// How the browsers are driven: Firefox headless over WebDriver BiDi (private profile, no display); WebKit is MiniBrowser
// under WebKitWebDriver on a private Xvfb screen. Only the processes started here are killed.
//
// WebKit drops a Secure cookie sent over plain http (even on localhost), and every cookie of the site is Secure (decisions
// 2026-11-30), so over http WebKit checks only the pages that need no cookie; the builder flow runs in Firefox. WebKit's
// smallest window is about 405 px wide, so its "390" and "360" runs are really about 405 px.
//
// Proves: the pages lay out as stated in Firefox and WebKitGTK (no horizontal scroll, one h1, no broken picture, the 404 page
// answers 404) and, in Firefox, no JavaScript error in the browser's log and the builder saves a budget. Does NOT prove: real
// Safari (fonts, the iPhone toolbar, touch, the date picker), real phones, the dark theme, or how anything looks to the eye
// (use --shots and look).

import { spawn } from "node:child_process";
import fs from "node:fs";
import net from "node:net";
import os from "node:os";
import path from "node:path";

const argv = process.argv.slice(2);
const flag = (name) => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
const BASE = (argv.find((a, i) => !a.startsWith("--") && !["--only", "--shots"].includes(argv[i - 1])) || "http://localhost:5090").replace(/\/$/, "");
const ONLY = flag("--only");
const SHOTS = flag("--shots");
const VIEWPORTS = [{ name: "desktop", width: 1440, height: 900 }, { name: "phone", width: 390, height: 844 }, { name: "small phone", width: 360, height: 740 }];

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const freePort = () => new Promise((resolve, reject) => { const s = net.createServer(); s.once("error", reject); s.listen(0, "127.0.0.1", () => { const { port } = s.address(); s.close(() => resolve(port)); }); });
const killGroup = (child, sig = "SIGKILL") => { if (child?.pid && child.exitCode === null) { try { process.kill(-child.pid, sig); } catch { /* gone */ } } };
const cleanEnv = (extra = {}) => { const e = { ...process.env, ...extra }; delete e.DISPLAY; delete e.WAYLAND_DISPLAY; return e; };

// What the page-side code can use.
const PRE = `
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const waitFor = async (fn, ms = 8000) => { const t = Date.now(); while (Date.now() - t < ms) { try { const v = fn(); if (v) return v; } catch { /* not yet */ } await sleep(50); } return null; };
const q = (s) => document.querySelector(s);
const overflow = () => document.documentElement.scrollWidth - document.documentElement.clientWidth;
// the elements that stick out past the right edge (the widest first): what to look at when overflow() > 0
const offenders = () => overflow() <= 0 ? [] : [...document.querySelectorAll("body *")].map((e) => ({ e, r: e.getBoundingClientRect() })).filter((x) => x.r.width > 0 && x.r.right > document.documentElement.clientWidth + 0.5)
  .sort((a, b) => b.r.right - a.r.right).slice(0, 4).map((x) => x.e.tagName.toLowerCase() + (typeof x.e.className === "string" && x.e.className ? "." + x.e.className.trim().split(/\\s+/).join(".") : "") + " right=" + Math.round(x.r.right));
const broken = () => [...document.images].filter((i) => i.complete && i.naturalWidth === 0 && i.getAttribute("src")).length;
`;

// ============================================================ the drivers
// A page object: goto(url), eval(fn) (fn runs in the page, may be async, returns JSON-able data), resize(w, h), shot(file), errors()
async function firefox() {
  const port = await freePort();
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), "peekbox-ff-"));
  const child = spawn("firefox", ["--headless", "--no-remote", `--remote-debugging-port=${port}`, "-profile", profile, "about:blank"], { env: cleanEnv({ MOZ_HEADLESS: "1" }), stdio: "ignore", detached: true });
  let ws = null;
  for (let i = 0; i < 60 && !ws; i++) {
    await sleep(500);
    ws = await new Promise((resolve) => { const s = new WebSocket(`ws://127.0.0.1:${port}/session`); s.onopen = () => resolve(s); s.onerror = () => resolve(null); });
  }
  if (!ws) { killGroup(child); throw new Error("Firefox did not offer WebDriver BiDi on its debugging port"); }
  let id = 0; const waiting = new Map(); const errors = [];
  ws.onmessage = (m) => {
    const d = JSON.parse(m.data);
    if (d.id && waiting.has(d.id)) { const { resolve, reject } = waiting.get(d.id); waiting.delete(d.id); d.type === "error" ? reject(new Error(`${d.error}: ${d.message}`)) : resolve(d.result); }
    else if (d.method === "log.entryAdded" && d.params.level === "error") errors.push(`${d.params.type}: ${d.params.text}`.slice(0, 200));
  };
  const send = (method, params = {}) => new Promise((resolve, reject) => { const i = ++id; waiting.set(i, { resolve, reject }); ws.send(JSON.stringify({ id: i, method, params })); });
  await send("session.new", { capabilities: {} });
  await send("session.subscribe", { events: ["log.entryAdded"] });
  const { context } = await send("browsingContext.create", { type: "tab" }); // a fresh foreground tab (focus and keys need it)
  const version = (await send("session.status").catch(() => ({})))?.message || "";
  return {
    name: "Firefox", version: version || "160",
    errors: () => errors.splice(0),
    resize: (w, h) => send("browsingContext.setViewport", { context, viewport: { width: w, height: h }, devicePixelRatio: 1 }),
    goto: (url) => send("browsingContext.navigate", { context, url, wait: "complete" }),
    eval: async (fn) => {
      const expression = `(async () => { ${PRE} return JSON.stringify(await (${fn.toString()})()); })()`;
      const r = await send("script.evaluate", { expression, target: { context }, awaitPromise: true, resultOwnership: "none" });
      if (r.type !== "success") throw new Error(`page script failed: ${r.exceptionDetails?.text ?? JSON.stringify(r).slice(0, 200)}`);
      return JSON.parse(r.result.value);
    },
    shot: async (file) => { const r = await send("browsingContext.captureScreenshot", { context, origin: "viewport" }); fs.writeFileSync(file, Buffer.from(r.data, "base64")); },
    close: async () => { try { await send("browser.close"); } catch { /* closing */ } killGroup(child); fs.rmSync(profile, { recursive: true, force: true }); },
  };
}

async function webkit() {
  const port = await freePort();
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "peekbox-wk-"));
  const env = cleanEnv({ XDG_CONFIG_HOME: `${home}/config`, XDG_DATA_HOME: `${home}/data`, XDG_CACHE_HOME: `${home}/cache`, XDG_STATE_HOME: `${home}/state`,
    GSETTINGS_BACKEND: "keyfile", GDK_BACKEND: "x11", GTK_A11Y: "none", WEBKIT_DISABLE_DMABUF_RENDERER: "1", LIBGL_ALWAYS_SOFTWARE: "1" });
  // a tall private screen, so a window of any page height fits; nothing opens on the real display
  const child = spawn("dbus-run-session", ["--", "xvfb-run", "-a", "-s", "-screen 0 1700x6000x24", "WebKitWebDriver", "--host=127.0.0.1", `--port=${port}`], { env, stdio: "ignore", detached: true });
  const api = `http://127.0.0.1:${port}`;
  const call = async (method, p, body) => { const r = await fetch(api + p, { method, headers: { "Content-Type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) }); const j = await r.json().catch(() => ({})); if (!r.ok) throw new Error(`${method} ${p}: ${j.value?.message ?? r.status}`); return j.value; };
  let up = false;
  for (let i = 0; i < 60 && !up; i++) { await sleep(500); up = await fetch(`${api}/status`).then((r) => r.ok).catch(() => false); }
  if (!up) { killGroup(child); throw new Error("WebKitWebDriver did not start (is webkitgtk6.0 installed? xvfb-run? dbus-run-session?)"); }
  const caps = { capabilities: { alwaysMatch: { browserName: "MiniBrowser", "webkitgtk:browserOptions": { binary: "/usr/libexec/webkitgtk-6.0/MiniBrowser", args: ["--automation"] } } } };
  const session = (await call("POST", "/session", caps)).sessionId;
  const s = (p) => `/session/${session}${p}`;
  return {
    name: "WebKit (MiniBrowser)", version: "WebKitGTK",
    errors: () => [], // classic WebDriver has no console log
    resize: (w, h) => call("POST", s("/window/rect"), { x: 0, y: 0, width: w, height: h }),
    goto: (url) => call("POST", s("/url"), { url }),
    eval: async (fn) => {
      const script = `const done = arguments[arguments.length - 1]; (async () => { ${PRE} return JSON.stringify(await (${fn.toString()})()); })().then(done, (e) => done("__PAGE_ERROR__" + e));`;
      const out = await call("POST", s("/execute/async"), { script, args: [] });
      if (typeof out === "string" && out.startsWith("__PAGE_ERROR__")) throw new Error(`page script failed: ${out.slice(14, 200)}`);
      return JSON.parse(out);
    },
    shot: async (file) => { fs.writeFileSync(file, Buffer.from(await call("GET", s("/screenshot")), "base64")); },
    close: async () => { try { await call("DELETE", s("")); } catch { /* closing */ } killGroup(child); fs.rmSync(home, { recursive: true, force: true }); },
  };
}

// ============================================================ the pages
// Public pages of the shop; the third column says whether the page needs a cookie (WebKit skips those over http).
// [path, label, needs a cookie, expected h1 count (default 1)]. /legal holds Terms and Privacy, two documents, so two h1: a finding for the repo review.
const PAGES = [
  ["/", "home", false],
  ["/builder", "builder", true],
  ["/dip/tet", "occasion Tet", false], ["/dip/valentine", "occasion Valentine", false], ["/dip/phu-nu", "occasion 8/3 and 20/10", false],
  ["/dip/trung-thu", "occasion Trung thu", false], ["/dip/20-11", "occasion 20/11", false], ["/dip/giang-sinh", "occasion Giang sinh", false],
  ["/items/tra-sen", "item", true],
  ["/cart", "cart", true], ["/checkout", "checkout", true], ["/track", "track", true],
  ["/about", "about", false], ["/blog", "blog", false], ["/legal", "legal", false, 2],
  ["/admin/login", "admin sign-in", true],
];

// Runs in the page: what every page must satisfy.
const measure = async () => {
  await sleep(500);
  return { overflow: overflow(), off: offenders(), broken: broken(), h1: document.querySelectorAll("h1").length, title: document.title };
};

// The builder: save a budget and a date, and see the page come back showing them (so the cookie was accepted).
const saveBudget = async () => {
  const form = [...document.forms].find((f) => f.querySelector("[name=budget]"));
  form.querySelector("[name=budget]").value = "300000";
  const date = form.querySelector("[name=date], [type=date]");
  if (date) date.value = new Date(Date.now() + 6 * 864e5).toISOString().slice(0, 10);
  form.requestSubmit();
  return true;
};
const readBudget = async () => { await sleep(1200); return { text: /300\.000/.test(document.body.innerText), overflow: overflow() }; };

// ============================================================ the checks
const results = [];
async function runBrowser(driver, site) {
  const log = (name, cond, extra = "") => { results.push({ browser: driver.name, name, ok: Boolean(cond) }); console.log(`${cond ? "ok  " : "FAIL"}  ${driver.name} :: ${name}${!cond && extra ? " :: " + extra : ""}`); };
  const shot = async (tag) => { if (SHOTS) { fs.mkdirSync(SHOTS, { recursive: true }); await driver.shot(path.join(SHOTS, `${driver.name.split(" ")[0].toLowerCase()}-${tag}.png`)).catch(() => {}); } };
  const ev = (fn) => driver.eval(fn).catch((e) => ({ __error: e.message }));
  const isWebkit = driver.name.startsWith("WebKit");
  const pages = PAGES.filter(([, , cookie]) => !(isWebkit && cookie && site.startsWith("http:")));   // [path, label, needs a cookie, expected h1 count (default 1)]
  const post = (await (await fetch(`${BASE}/blog`)).text()).match(/href="(\/blog\/[^"]+)"/)?.[1];
  if (post) pages.push([post, "blog post", false]);

  for (const vp of VIEWPORTS) {
    const tag = (s) => `${vp.name} ${vp.width}px: ${s}`;
    await driver.resize(vp.width, vp.height);
    const bad = [];
    for (const [pagePath, label, , h1s = 1] of pages) {
      await driver.goto(`${site}${pagePath}`);
      const m = await ev(measure);
      if (!(m.overflow <= 0 && m.broken === 0 && m.h1 === h1s && !m.__error)) bad.push(`${label} ${JSON.stringify({ o: m.overflow, off: m.off, br: m.broken, h1: m.h1, err: m.__error })}`);
      await shot(`${vp.name}-${label.replace(/[^a-z0-9]+/gi, "_")}`);
    }
    log(tag(`${pages.length} pages: no horizontal scroll, one h1, no broken picture`), bad.length === 0, bad.join(" | "));

    const status = await fetch(`${BASE}/khong-co-trang-nay`).then((r) => r.status);
    await driver.goto(`${site}/khong-co-trang-nay`);
    const nf = await ev(measure);
    log(tag("an unknown address: the 404 page, with its status, no horizontal scroll"), status === 404 && nf.overflow <= 0 && nf.h1 === 1, JSON.stringify({ status, nf }));

    if (!isWebkit || !site.startsWith("http:")) {
      await driver.goto(`${site}/builder`);
      await ev(saveBudget);
      await sleep(1200);
      const saved = await ev(readBudget);
      log(tag("builder: a saved budget comes back on the page (the Secure __Host- cookie was accepted)"), saved.text && saved.overflow <= 0, JSON.stringify(saved));
      await shot(`${vp.name}-builder-saved`);
    }
  }
  const errs = driver.errors();
  if (driver.name === "Firefox") log("no JavaScript error in the browser's log on any page", errs.length === 0, errs.slice(0, 3).join(" | "));
}

// ============================================================ go
try { const r = await fetch(`${BASE}/healthz`); if (!r.ok) throw new Error(String(r.status)); }
catch (e) { console.error(`cross-browser-check: no Peekbox server answers at ${BASE} (${e.message}). Start one first.`); process.exit(2); }

const wanted = [["firefox", firefox], ["webkit", webkit]].filter(([n]) => !ONLY || ONLY === n);
if (wanted.length === 0) { console.error("cross-browser-check: --only takes firefox or webkit"); process.exit(2); }
for (const [name, start] of wanted) {
  let driver = null;
  try {
    driver = await start();
    console.log(`\n== ${driver.name} ==`);
    await runBrowser(driver, BASE);
  } catch (e) {
    results.push({ browser: name, name: "the browser ran the checks", ok: false });
    console.log(`FAIL  ${name} :: could not run: ${e.message}`);
  } finally { if (driver) await driver.close(); }
}
const bad = results.filter((r) => !r.ok);
console.log(`\n${results.length - bad.length} passed, ${bad.length} failed (${[...new Set(results.map((r) => r.browser))].join(", ")})`);
process.exit(bad.length ? 1 : 0);
