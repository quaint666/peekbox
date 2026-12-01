// The cart's ward menu (wave 5). The page works without this file: a GET form with a button inside <noscript>. With it, a chosen ward
// asks the server for the same page, and only the numbers are swapped in (the sums, the total and the checkout link, and the phone's
// bar), never the menu, so the keyboard keeps its place. The server works out every number; this file never does. The newest answer
// wins; a failed request sends the form the plain way.
import { fetchPage } from './lib/page.js';
import { markBusy } from './lib/busy.js';

const form = document.querySelector<HTMLFormElement>('#cart-ward-form');
const menu = form?.querySelector<HTMLSelectElement>('select') ?? null;
const PARTS = ['.cart-sums', '.cart-summary__end', '.cart-bar'];
// Arrow keys on a closed menu change its value at each press: asking at once would fetch once per ward passed.
const KEYS_IDLE_MS = 400;

let latest = 0;
let timer = 0;

async function show(): Promise<void> {
  if (!form || !menu) {
    return;
  }

  const asked = ++latest;
  const url = new URL(form.action);
  if (menu.value) {
    url.searchParams.set('ward', menu.value);
  }

  const summary = document.querySelector('.cart-summary');
  const done = summary ? markBusy(summary) : () => {};
  try {
    const { page, redirected } = await fetchPage(url, { headers: { Accept: 'text/html' } });
    if (redirected || asked !== latest) {
      return;   // a redirect means the box changed (it is empty now): leave the page as it is
    }

    for (const selector of PARTS) {
      const fresh = page.querySelector(selector);
      const old = document.querySelector(selector);
      if (fresh && old) {
        old.replaceWith(document.importNode(fresh, true));
      }
    }
    history.replaceState(null, '', url.search ? `${url.pathname}${url.search}` : url.pathname);
  } catch {
    if (asked === latest) {
      form.submit();
    }
  } finally {
    done();
  }
}

let byKeys = false;
menu?.addEventListener('keydown', () => { byKeys = true; });
menu?.addEventListener('pointerdown', () => { byKeys = false; window.clearTimeout(timer); });
menu?.addEventListener('change', () => {
  window.clearTimeout(timer);
  if (byKeys) {
    timer = window.setTimeout(() => void show(), KEYS_IDLE_MS);   // a choice with the pointer is asked at once
  } else {
    void show();
  }
});
form?.addEventListener('submit', (event) => {
  event.preventDefault();
  window.clearTimeout(timer);
  void show();
});
