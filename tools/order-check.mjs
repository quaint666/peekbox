// Reads, writes and deletes through the pages of a running Peekbox, as a visitor would: the body of the upgrade test
// (tools/upgrade-check.sh). It places real cash orders, so run it only against a throwaway database.
//
//   node tools/order-check.mjs write  <baseUrl> <state.json>   place an order, clear a box, and leave two boxes half done
//   node tools/order-check.mjs verify <baseUrl> <state.json>   read that order, finish one box, clear the other
//
// `write` against one version and `verify` against another is what a deploy or a rollback does to a visitor. The same
// copy of this file drives both versions, so a form's fields must be accepted by the old and the new one: add fields,
// do not rename them.
import { readFileSync, writeFileSync } from "node:fs";

const [command, base, stateFile] = process.argv.slice(2);
if (!["write", "verify"].includes(command) || !base || !stateFile) {
  console.error("usage: node tools/order-check.mjs write|verify <baseUrl> <state.json>");
  process.exit(2);
}

const ITEM = "nen-thom"; // a sample item with no expiry date, so the check does not stop working on a date
const PHONE = "0900000001";
const RECIPIENT = "Upgrade Check"; // plain letters: the page shows it as typed

function fail(message) {
  console.error(`order-check: ${message}`);
  process.exit(1);
}

// One visitor: the cookies are the whole state, so a saved jar carries on against another version of the site.
function visitor(cookies = {}) {
  async function send(path, form) {
    const response = await fetch(base + path, {
      method: form ? "POST" : "GET",
      redirect: "manual",
      body: form && new URLSearchParams(form),
      headers: {
        "X-Forwarded-Proto": "https",
        "Sec-Fetch-Site": "same-origin",
        Cookie: Object.entries(cookies).map(([name, value]) => `${name}=${value}`).join("; "),
      },
    });
    for (const line of response.headers.getSetCookie()) {
      const pair = line.split(";")[0];
      const name = pair.slice(0, pair.indexOf("="));
      const value = pair.slice(name.length + 1);
      if (value) cookies[name] = value;
      else delete cookies[name];
    }
    return { status: response.status, location: response.headers.get("location") ?? "", text: await response.text() };
  }

  async function page(path) {
    const response = await send(path);
    if (response.status !== 200) fail(`GET ${path}: status ${response.status} ${response.location}`);
    return response.text;
  }

  // Posts a form with the anti-forgery token of the page it is on; every one of these answers with a redirect.
  async function post(from, action, fields) {
    const token = (await page(from)).match(/name="__RequestVerificationToken" type="hidden" value="([^"]+)"/)?.[1];
    if (!token) fail(`no form token on ${from}`);
    const response = await send(action, { ...fields, __RequestVerificationToken: token });
    if (response.status !== 302) fail(`POST ${action}: status ${response.status}, expected a redirect`);
    return response.location;
  }

  return { cookies, send, page, post };
}

// Empty box: the checkout sends the visitor to the cart. A box with something in it: the checkout opens.
async function boxIsEmpty(who) {
  const response = await who.send("/checkout");
  if (response.status === 200) return false;
  if (response.status === 302 && response.location === "/cart") return true;
  return fail(`GET /checkout: status ${response.status} ${response.location}`);
}

async function newBox() {
  const who = visitor();
  const day = new Date(Date.now() + 14 * 86_400_000).toISOString().slice(0, 10);
  await who.post("/builder", "/builder", { budget: "500000", deliveryDate: day });
  await who.post("/builder", "/builder/quantity", { slug: ITEM, quantity: "1" });
  if (await boxIsEmpty(who)) fail(`${ITEM} did not go into the box`);
  return who;
}

async function clearBox(who) {
  await who.post("/cart", "/cart/clear", {});
  if (!(await boxIsEmpty(who))) fail("the box is not empty after clearing it");
}

async function placeOrder(who) {
  const ward = (await who.page("/checkout")).match(/<select[^>]*id="ward"[\s\S]*?<option value="(\d+)"/)?.[1];
  if (!ward) fail("no ward to choose on /checkout");
  const path = await who.post("/checkout", "/checkout", {
    senderName: "Upgrade Sender",
    senderPhone: PHONE,
    recipientName: RECIPIENT,
    recipientPhone: PHONE,
    ward,
    street: "1 Sample Street",
    window: "Morning",
    payment: "CashOnDelivery",
  });
  if (!path.startsWith("/orders/")) fail(`the order was not placed: redirected to ${path}`);
  const number = (await who.page(path)).match(/PEEK\d+/)?.[0];
  if (!number) fail("no order number on the order page");
  return { path, number };
}

async function readOrder({ path, number }) {
  const who = visitor();
  const text = await who.page(path);
  if (!text.includes(number) || !text.includes(RECIPIENT)) fail(`order ${number} does not show its number and recipient`);
  const found = await who.post("/track", "/track", { number, phone: PHONE });
  if (found !== path) fail(`tracking ${number} led to ${found}`);
}

if (command === "write") {
  const order = await placeOrder(await newBox());
  await readOrder(order);
  await clearBox(await newBox());
  const toFinish = await newBox();
  const toClear = await newBox();
  writeFileSync(stateFile, JSON.stringify({ order, toFinish: toFinish.cookies, toClear: toClear.cookies }));
} else {
  const state = JSON.parse(readFileSync(stateFile, "utf8"));
  await readOrder(state.order);
  await readOrder(await placeOrder(visitor(state.toFinish)));
  await clearBox(visitor(state.toClear));
}
console.log(`ok    order-check ${command}`);
