// Step 2 of the builder in the browser (rule 18: the server owns the state, scripts make it smoother). The page works
// without this file: the item filters are a plain GET form (without scripts a "Lọc" button sends it), and "Thêm", − and
// + are plain POST forms that reload the page. This file asks for the same list in the background as soon as a tick or
// the sort menu changes, or a moment after the last letter typed in the search box, and swaps in the server's answer;
// it sends the add forms in the background so the page does not jump.

import { createSay } from './lib/box-say.js';
import { createUndo } from './lib/box-undo.js';
import { wirePackaging } from './lib/box-packaging.js';
import { markBusy } from './lib/busy.js';
import { updateEdges, wireEdges } from './lib/edges.js';
import { fetchPage } from './lib/page.js';
import { nudgeChips, wireHint } from './lib/phone-hints.js';
import { wireRows, type RowPosition } from './lib/rows.js';
import { wireSearchPin } from './lib/search-pin.js';
import { wireSuggestions } from './lib/suggest.js';
import { swap } from './lib/swap.js';

const feedback = createSay();
const { showToast, announce, say } = feedback;
const undo = createUndo(feedback);
const phone = window.matchMedia('(max-width: 899px)');

const filters = document.querySelector<HTMLFormElement>('form.item-filters');

// Arrow keys on a closed menu change its value at once. Sending then would reload the page on the first press, so a
// keyboard user could never reach the third choice. A change made with keys therefore waits for Enter, or for the
// visitor to leave the menu; a choice made with the mouse is sent at once.
let changedByKeys = false;

filters?.addEventListener('keydown', (event) => {
  if (!(event.target instanceof HTMLSelectElement)) {
    return;
  }

  if (event.key === 'Enter') {
    event.preventDefault();
    searchNow();
  } else if (event.key !== 'Tab' && event.key !== 'Shift') {
    changedByKeys = true;
  }
});

filters?.addEventListener('pointerdown', (event) => {
  if (event.target instanceof HTMLSelectElement) {
    changedByKeys = false;
  }
});

filters?.addEventListener('change', (event) => {
  const target = event.target;
  if (target instanceof HTMLSelectElement && changedByKeys) {
    target.dataset['pending'] = 'true';
    return;
  }

  if ((target instanceof HTMLInputElement && target.type === 'checkbox') || target instanceof HTMLSelectElement) {
    searchNow();
  }
});

// "Xem n món" under a list, and Enter: the same answer in the background, then the open list closes. If the background
// request fails the form is sent the plain way.
filters?.addEventListener('submit', (event) => {
  event.preventDefault();
  closeFacets();
  searchNow(submitPlain);
});

filters?.addEventListener('focusout', (event) => {
  const target = event.target;
  if (target instanceof HTMLSelectElement && target.dataset['pending'] === 'true') {
    delete target.dataset['pending'];
    searchNow();
  }
});

// ---- Live list ----
// While the visitor types in "Tìm món", and when a tick or the sort changes, the same GET the form would send is fetched in
// the background. From the answer come the block of results (#ket-qua: the count, the ticked values, the "no match" card
// and the rows or the grid) and every count of the filters (applyList). The server does the matching and the counting, so
// "banh" finds "Bánh gừng" exactly as it does after Enter, and this file never works out anything.
const SEARCH_DELAY_MS = 250;
const search = document.getElementById('item-search');
let searchTimer = 0;
let searchSerial = 0;
let searchRequest: AbortController | null = null;

const pin = wireSearchPin(search, phone);

// The suggestion list under the field (F17, lib/suggest.ts).
const suggestions = pin.element && search instanceof HTMLInputElement && filters
  ? wireSuggestions({ pin: pin.element, field: search, form: filters, search: (onFail, address) => searchNow(onFail, address), swap })
  : null;

function stopSearch(): void {
  window.clearTimeout(searchTimer);
  searchRequest?.abort();
  searchSerial += 1;
}

// The parts of the filters whose counts depend on the list: each list's button, values and foot (the open one stays open,
// and a tick that had focus gets it back), the category tabs (their links keep the filters), the "Lọc" button and its
// sheet (unless open). The chip row itself stays, so it keeps its sideways scroll.
function applyList(fresh: Document): void {
  for (const facet of document.querySelectorAll<HTMLDetailsElement>('details.facet')) {
    const next = fresh.getElementById(facet.id);
    if (!next) {
      continue;
    }

    const focused = document.activeElement instanceof HTMLInputElement && facet.contains(document.activeElement) ? document.activeElement : null;
    for (const part of ['.facet__summary', '.facet-list', '.facet__foot']) {
      const old = facet.querySelector(part);
      const replacement = next.querySelector(part);
      if (old && replacement) {
        old.replaceWith(document.importNode(replacement, true));
      }
    }

    if (focused) {
      facet.querySelector<HTMLInputElement>(`input[name="${CSS.escape(focused.name)}"][value="${CSS.escape(focused.value)}"]`)?.focus();
    }
  }

  swap('.cat-tabs', fresh);
  swap('.filter-pin', fresh);
  if (document.querySelector('#bo-loc-tat-ca:popover-open') === null) {
    swap('#bo-loc-tat-ca', fresh);
  }
}

function closeFacets(except?: Element): void {
  for (const open of document.querySelectorAll<HTMLDetailsElement>('details.facet[open]')) {
    if (open !== except) {
      open.open = false;
    }
  }
}

function submitPlain(): void {
  filters?.submit();
}

// The address the form would open, or `address` (a suggestion's link). onFail: what to do when the background request fails.
function searchNow(onFail?: () => void, address?: URL): void {
  if (!filters) {
    return;
  }

  const query = new URLSearchParams(Array.from(new FormData(filters), ([name, value]) => [name, String(value)]));
  const url = address ?? new URL(filters.action);
  if (!address) {
    url.search = query.toString();
  }

  stopSearch();
  const serial = searchSerial;
  const typing = document.activeElement === search;
  searchRequest = new AbortController();
  fetchPage(url, { signal: searchRequest.signal })
    .then(({ page: fresh }) => {
      // Only the newest request may change the page: a slow answer to "ba" must not replace the one for "banh".
      const results = document.getElementById('ket-qua');
      if (serial !== searchSerial || !results) {
        return;
      }

      swap('#ket-qua', fresh);
      applyList(fresh);
      const heard = suggestions?.apply(fresh) ?? '';
      updateEdges();
      const shown = document.getElementById('ket-qua');
      if (shown) {
        shown.classList.add('is-entering');   // the cards come in softly (builder-items.css)
        wireRows(shown, writePosition);
        wireHint();
        say(`${shown.querySelector('.items__count span')?.textContent?.trim() ?? ''} ${heard}`.trim());
        // On a phone the first answer scrolls the list up under the box; once the box is pinned the list is already there.
        if (typing && phone.matches && !pin.isPinned()) {
          shown.scrollIntoView({ block: 'start', behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
        }

        pin.schedule();
      }

      // The address now says what is on screen, so reload and Back keep the search.
      window.history.replaceState(null, '', url);
    })
    .catch((error: unknown) => {
      // Cancelled, timed out or the server said no: the list stays as it was. Something pressed on purpose is sent the
      // plain way instead, so the page the server makes says what happened.
      if (!(error instanceof DOMException && error.name === 'AbortError')) {
        onFail?.();
      }
    });
}

function searchSoon(): void {
  window.clearTimeout(searchTimer);
  searchTimer = window.setTimeout(() => searchNow(), SEARCH_DELAY_MS);
}

if (search instanceof HTMLInputElement) {
  // A letter being composed (Telex, VNI) is not final yet: wait for the composition to end.
  search.addEventListener('input', (event) => {
    if (!(event instanceof InputEvent && event.isComposing)) {
      searchSoon();
    }
  });
  search.addEventListener('compositionend', searchSoon);
  // The × of a search box: some browsers announce it with this event (and only for emptying, so Enter, which also
  // raises it in some browsers, does not start a second request).
  search.addEventListener('search', () => {
    if (search.value === '') {
      searchSoon();
    }
  });
  // Enter searches at once instead of waiting out the delay. Sent the plain way it would only open the same address
  // again and add a step to Back; the live answer is already what that page would show.
  search.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && !event.isComposing) {
      event.preventDefault();
      searchNow(submitPlain);
      // The keyboard's search key: on a touch screen the keyboard goes away so the list can be seen.
      if (window.matchMedia('(pointer: coarse)').matches) {
        search.blur();
      }
    }
  });

  // A touch screen's keyboard covers half of the screen. A tap anywhere outside the box closes it (a tap on a button or
  // a link still does what it says), and so does the start of a swipe, when the browser takes the touch over to scroll
  // the page (pointercancel). Some browsers keep the keyboard open on a tap on plain text, so this is done here.
  const closeKeyboard = (event: PointerEvent): void => {
    const inside = event.target instanceof Node && pin.element?.contains(event.target);
    if (event.pointerType === 'touch' && document.activeElement === search && !inside) {
      search.blur();
    }
  };
  document.addEventListener('pointerup', closeKeyboard);
  document.addEventListener('pointercancel', closeKeyboard);
}

// ---- "Thêm", − and + (F20) ----
// The form is sent in the background. The server answers as it does without scripts: it saves, then redirects to the
// builder page. This file reads the new page and swaps in what changed: every card's add control (one item can change
// "Vượt X" on the others), "Hộp của bạn", the phone bar, the step strip, the header's cart count and step 3. It never works out a price: every
// number it shows comes from the server's page.

let sending = false;

type Place = 'card' | 'panel';

function placeOf(form: HTMLFormElement): Place {
  return form.closest('#hop-cua-ban') ? 'panel' : 'card';
}

function controlRoot(place: Place, slug: string, root: ParentNode = document): HTMLElement | null {
  return root.querySelector<HTMLElement>(place === 'card' ? `#mon-${CSS.escape(slug)}` : `#hop-${CSS.escape(slug)}`);
}

function nameOf(slug: string): string {
  const card = document.querySelector(`#mon-${CSS.escape(slug)} .item-card__name`);
  const line = document.querySelector(`#hop-${CSS.escape(slug)} .box-line__name`);
  return (card ?? line)?.textContent?.trim() ?? '';
}

function quantityIn(root: ParentNode, slug: string): number {
  const count = root.querySelector(`#mon-${CSS.escape(slug)} .qty__count, #hop-${CSS.escape(slug)} .qty__count`);
  return count ? Number(count.textContent) : 0;
}

// "Hộp của bạn" is the phone's sheet too: a sheet that is open stays open when the new panel comes in.
function swapPanel(fresh: Document): void {
  const wasOpen = document.querySelector('#hop-cua-ban:popover-open') !== null;
  swap('#hop-cua-ban', fresh);
  if (wasOpen) {
    document.getElementById('hop-cua-ban')?.showPopover();
  }
}

function applyPage(fresh: Document): void {
  for (const foot of fresh.querySelectorAll('.item-card .item-card__foot')) {
    const id = foot.closest('.item-card')?.id;
    const old = id ? document.querySelector(`#${CSS.escape(id)} .item-card__foot`) : null;
    old?.replaceWith(document.importNode(foot, true));
  }

  // "Trong hộp" on a card: its border (the class) and its status pill.
  for (const card of fresh.querySelectorAll<HTMLElement>('.item-card')) {
    const old = document.getElementById(card.id);
    if (old) {
      old.className = card.className;
      const tag = card.querySelector('.item-card__tag');
      if (tag) {
        old.querySelector('.item-card__tag')?.replaceWith(document.importNode(tag, true));
      }
    }
  }

  // The "✓ n" of each row's title.
  for (const title of fresh.querySelectorAll('.item-row__title')) {
    if (title.id) {
      swap(`#${CSS.escape(title.id)}`, fresh);
    }
  }

  swapPanel(fresh);   // with the packaging: the lock note while the box is empty, the tiles once it is not
  swap('.box-bar', fresh);
  swap('.cart-link', fresh);   // the header's count: the first item puts the hamper in the cart, the last takes it out
  updateEdges();
}

// Focus goes back to the same button; when it is gone or off (− at 1 brings "Thêm" back, + turns off at the stock or
// the budget), to the nearest one that is there. A line that left "Hộp của bạn" sends focus to the panel's title.
function refocus(place: Place, slug: string, step: string): void {
  const root = controlRoot(place, slug);
  for (const wanted of [step, 'add', 'plus', 'minus']) {
    const button = root?.querySelector<HTMLButtonElement>(`[data-qty-step="${wanted}"]`);
    if (button && !button.disabled) {
      button.focus();
      return;
    }
  }

  const title = document.getElementById(place === 'panel' ? 'box-title' : 'items-title');
  if (title) {
    title.tabIndex = -1;
    title.focus();
  }
}

// ---- The answer to an add (decision 2026-11-20) ----
// A card that got one more of its item shows a soft ring once, the − n + control that appears when the first one is added
// pops in, and the header's cart and the phone's "Xem hộp" button grow once. Only the CSS moves (and only for visitors who
// have not asked for less motion); this adds the classes once the new numbers are on screen. A class added again does not
// restart an animation, so it is taken off and put back.
function replay(element: Element | null, name: string): void {
  if (!element) {
    return;
  }

  element.classList.remove(name);
  void element.getBoundingClientRect();
  element.classList.add(name);
}

function celebrate(place: Place, slug: string, before: number, now: number): void {
  if (now <= before) {
    return;
  }

  replay(document.getElementById(`mon-${slug}`), 'is-added');
  if (before === 0) {
    replay(controlRoot(place, slug)?.querySelector('.qty') ?? null, 'is-new');
  }

  for (const counter of document.querySelectorAll('.cart-link, .box-bar__open')) {
    replay(counter, 'is-bump');
  }
}

// What changed, in words: "Đã thêm Trà sen" and, on the next line, "Còn lại 320.000đ". The amount left is read from the new
// panel the server sent. Two lines, not one line with a dot between them: a dot can end up alone at the start of the second line.
function message(name: string, before: number, asked: number, now: number): string {
  const left = document.querySelector('#hop-cua-ban .box-sums__row--left strong, #hop-cua-ban .box-sums__row--over strong')?.textContent?.trim() ?? '';
  const over = document.querySelector('#hop-cua-ban .box-sums__row--over') !== null;
  const money = over ? `Vượt ngân sách ${left}` : `Còn lại ${left}`;
  if (now !== asked) {
    return `Không thêm được ${name}\n${money}`;
  }

  const count = now > 1 ? ` (${now} trong hộp)` : '';
  return now > before ? `Đã thêm ${name}${count}\n${money}` : `Đã bớt ${name}${count}\n${money}`;
}

// Sends one change to the box and shows what came of it. The submit handler below and the undo card both use it; `failed` is what
// is done when the background request goes wrong (the form is sent the plain way; an undo says so in a toast).
function change(body: FormData, action: string, slug: string, place: Place, step: string, busy: HTMLFormElement | null, failed: () => void): void {
  const asked = Math.max(Number(body.get('quantity')), 0);
  const name = nameOf(slug);
  const before = quantityIn(document, slug);
  sending = true;
  const done = busy ? markBusy(busy) : () => {};
  undo.hide();

  fetchPage(action, { method: 'POST', body })
    .then(({ page: fresh }) => {
      applyPage(fresh);
      refocus(place, slug, step);
      const now = quantityIn(document, slug);
      const removed = before > 0 && asked === 0 && now === 0;
      // A removal is one line: the panel and the phone bar already show the money.
      const text = removed ? `Đã bỏ ${name} khỏi hộp.` : message(name, before, asked, now);
      if (removed) {
        // The box as it was, to put back: the same form with the amount that was in it.
        const again = new FormData();
        for (const [key, value] of body.entries()) {
          again.append(key, key === 'quantity' ? String(before) : value);
        }
        say(text);
        undo.offer(text, name, () => {
          if (!sending) {
            change(again, action, slug, place, 'add', null, () => showToast('Không hoàn tác được. Hãy bấm “Thêm” ở món đó.'));
          }
        });
      } else {
        announce(text);
      }
      celebrate(place, slug, before, now);
    })
    .catch(failed)
    .finally(() => {
      sending = false;
      done();
    });
}

document.addEventListener('submit', (event) => {
  const form = event.target;
  if (!(form instanceof HTMLFormElement) || !form.matches('.qty, .qty-add-form') || form.dataset['plain'] === 'true') {
    return;
  }

  event.preventDefault();
  const submitter = event.submitter instanceof HTMLButtonElement ? event.submitter : null;
  if (sending || !submitter) {
    return;   // one change at a time: a second press while the first is on its way is dropped
  }

  const slug = new FormData(form).get('slug')?.toString() ?? '';
  change(new FormData(form, submitter), form.action, slug, placeOf(form), submitter.dataset['qtyStep'] ?? 'add', form, () => {
    // Anything unexpected: send the same form the plain way, so the page the server makes says what happened.
    form.dataset['plain'] = 'true';
    form.requestSubmit(submitter);
  });
});

// ---- Packaging (F33, lib/box-packaging.ts) ----
wirePackaging(announce);

// ---- Rows (decision 2026-11-17) ----
// The ← → buttons of every category row; under it, the position: "1–3 / 8 món",
// and "· đã xem hết" at the end, with the bar.
function writePosition(row: HTMLElement, position: RowPosition): void {
  const text = row.querySelector('[data-row-text]');
  const fill = row.querySelector<HTMLElement>('[data-row-fill]');
  if (!text || !fill) {
    return;
  }

  const count = row.querySelectorAll('.item-card').length;
  const last = Math.min(position.last, count);
  const first = Math.min(position.first, last);
  text.textContent = `${first}–${last} / ${count} món${position.atEnd ? ' · đã xem hết' : ''}`;
  fill.style.width = `${(position.atEnd ? 1 : last / Math.max(count, 1)) * 100}%`;
}

wireRows(document, writePosition);

wireHint();   // the phone's swipe hint (lib/phone-hints.ts); again after each swap of the list

// ---- Open lists ----
// One list of the filters open at a time; a click outside or Escape closes it (a <details> does neither by itself). On a
// phone the row first goes up under the header, as on Shopee, so the whole panel and its buttons fit above the bar.
document.addEventListener('toggle', (event) => {
  const facet = event.target;
  if (facet instanceof HTMLDetailsElement && facet.matches('details.facet') && facet.open) {
    closeFacets(facet);
    if (phone.matches) {
      facet.closest('.item-filters__row')?.scrollIntoView({ block: 'start', behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
    }
  }
}, true);

document.addEventListener('click', (event) => {
  const inside = event.target instanceof Element ? event.target.closest('details.facet') : null;
  closeFacets(inside ?? undefined);
});

document.addEventListener('keydown', (event) => {
  const open = document.querySelector<HTMLDetailsElement>('details.facet[open]');
  if (event.key === 'Escape' && open) {
    open.open = false;
    open.querySelector<HTMLElement>('summary')?.focus();
  }
});

// ---- Edges (2026-12-20) ----
// The fade at the edges of a list that scrolls is in lib/edges.ts (the occasion page's budget row uses it too).
wireEdges();

nudgeChips(phone);   // lib/phone-hints.ts
