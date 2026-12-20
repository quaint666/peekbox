// Step 2 of the builder in the browser (rule 18: the server owns the state, scripts make it smoother). The page works
// without this file: the item filters are a plain GET form (without scripts a "Lọc" button sends it), and "Thêm", − and
// + are plain POST forms that reload the page. This file asks for the same list in the background as soon as a tick or
// the sort menu changes, or a moment after the last letter typed in the search box, and swaps in the server's answer;
// it sends the add forms in the background so the page does not jump.

import { markBusy } from './lib/busy.js';
import { fetchPage } from './lib/page.js';
import { wireRows, type RowPosition } from './lib/rows.js';
import { wireSuggestions } from './lib/suggest.js';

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

// The box stays under the header on a phone while it has words or the cursor, from the moment its place has gone up
// under the header until the end of the list has too (the CSS is .search-pin.is-pinned). The box keeps its place in the page
// with a height, so pinning moves nothing else.
const phone = window.matchMedia('(max-width: 899px)');
const searchField = document.querySelector<HTMLElement>('.item-filters__search');
const searchPin = searchField?.querySelector<HTMLElement>('.search-pin') ?? null;
let pinFrame = 0;

function isPinned(): boolean {
  return searchPin?.classList.contains('is-pinned') === true;
}

function setPinned(on: boolean): void {
  if (!searchField || !searchPin || on === isPinned()) {
    return;
  }

  if (on) {
    searchField.style.height = `${searchField.getBoundingClientRect().height}px`;
  }

  searchPin.classList.toggle('is-pinned', on);
  searchPin.querySelector('label')?.classList.toggle('visually-hidden', on);
  if (!on) {
    searchField.style.height = '';
  }
}

function updatePin(): void {
  pinFrame = 0;
  const header = document.querySelector('.site-header');
  const results = document.getElementById('ket-qua');
  if (!searchField || !(search instanceof HTMLInputElement) || !header || !results || !phone.matches) {
    setPinned(false);
    return;
  }

  const top = header.getBoundingClientRect().bottom;
  const used = search.value !== '' || document.activeElement === search;
  setPinned(used && searchField.getBoundingClientRect().top < top && results.getBoundingClientRect().bottom > top);
}

function schedulePin(): void {
  if (pinFrame === 0) {
    pinFrame = window.requestAnimationFrame(updatePin);
  }
}

// The suggestion list under the field (F17, lib/suggest.ts).
const suggestions = searchPin && search instanceof HTMLInputElement && filters
  ? wireSuggestions({ pin: searchPin, field: search, form: filters, search: (onFail, address) => searchNow(onFail, address), swap })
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
        if (typing && phone.matches && !isPinned()) {
          shown.scrollIntoView({ block: 'start', behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
        }

        schedulePin();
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

window.addEventListener('scroll', schedulePin, { passive: true });
window.addEventListener('resize', schedulePin);
phone.addEventListener('change', schedulePin);

if (search instanceof HTMLInputElement) {
  search.addEventListener('focus', schedulePin);
  search.addEventListener('blur', schedulePin);
  schedulePin();
  // A letter being composed (Telex, VNI) is not final yet: wait for the composition to end.
  search.addEventListener('input', (event) => {
    schedulePin();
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
    const inside = event.target instanceof Node && searchPin?.contains(event.target);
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

const status = document.getElementById('box-status');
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

// Replaces old with its twin from the new page (same selector), adds it after `after` when it is new, or removes it.
function swap(selector: string, fresh: Document, after?: Element | null): void {
  const old = document.querySelector(selector);
  const next = fresh.querySelector(selector);
  if (old && next) {
    old.replaceWith(document.importNode(next, true));
  } else if (old) {
    old.remove();
  } else if (next && after) {
    after.after(document.importNode(next, true));
  }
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

const toast = document.getElementById('box-toast');
let toastTimer = 0;

// The same words, seen: the toast shows for a few seconds (screen readers hear the status instead).
function showToast(text: string): void {
  if (!toast) {
    return;
  }

  toast.textContent = text;
  // Shown again each time, so it comes above a sheet that was opened after it.
  if (toast.matches(':popover-open')) {
    toast.hidePopover();
  }
  toast.showPopover();
  window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => {
    toast.hidePopover();
  }, 3500);
}

// The toast shows what changed on one line and what is left on the next ("\n"); a screen reader hears the two as sentences.
function announce(text: string): void {
  showToast(text);
  say(text.replace(/\n/g, '. '));
}

// The status line that screen readers hear, without the toast.
function say(text: string): void {
  if (!status) {
    return;
  }

  // Emptied first, so the same words twice in a row are read again.
  status.textContent = '';
  window.setTimeout(() => {
    status.textContent = text;
  }, 50);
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

// ---- Undo after a removal (wave 5) ----
// Taking the last one of an item out of the box ("−" at 1) shows a card with "Hoàn tác" for a few seconds; it sends the same
// form again with the amount the box had. Only a removal gets it: a step of one is as easy to take back with "+". The card
// stays while the pointer or the keyboard is on it, so a slow hand is not run out of time. For a keyboard visitor the item's
// own "Thêm" button (focus goes back to it) is the way back, and it is as short.
const undo = document.getElementById('box-undo');
const undoText = undo?.querySelector<HTMLElement>('.box-undo__text') ?? null;
const undoButton = undo?.querySelector<HTMLButtonElement>('.box-undo__button') ?? null;
const UNDO_SHOWN_FOR_MS = 6000;
let undoTimer = 0;
let undoWith: (() => void) | null = null;

function hideUndo(): void {
  window.clearTimeout(undoTimer);
  undoWith = null;
  if (undo?.matches(':popover-open')) {
    undo.hidePopover();
  }
}

function armUndoTimer(): void {
  window.clearTimeout(undoTimer);
  undoTimer = window.setTimeout(hideUndo, UNDO_SHOWN_FOR_MS);
}

function offerUndo(text: string, name: string, restore: () => void): void {
  if (!undo || !undoText || !undoButton) {
    showToast(text);
    return;
  }

  // The toast of an earlier add sits at the same place and would peek out from under the card.
  window.clearTimeout(toastTimer);
  if (toast?.matches(':popover-open')) {
    toast.hidePopover();
  }

  undoText.textContent = text;
  undoButton.setAttribute('aria-label', `Hoàn tác: đưa ${name} trở lại hộp`);
  undoWith = restore;
  if (undo.matches(':popover-open')) {
    undo.hidePopover();
  }
  undo.showPopover();
  armUndoTimer();
}

undo?.addEventListener('pointerenter', () => window.clearTimeout(undoTimer));
undo?.addEventListener('focusin', () => window.clearTimeout(undoTimer));
undo?.addEventListener('pointerleave', armUndoTimer);
undo?.addEventListener('focusout', armUndoTimer);
undoButton?.addEventListener('click', () => {
  const restore = undoWith;
  hideUndo();
  restore?.();
});

// Sends one change to the box and shows what came of it. The submit handler below and the undo card both use it; `failed` is what
// is done when the background request goes wrong (the form is sent the plain way; an undo says so in a toast).
function change(body: FormData, action: string, slug: string, place: Place, step: string, busy: HTMLFormElement | null, failed: () => void): void {
  const asked = Math.max(Number(body.get('quantity')), 0);
  const name = nameOf(slug);
  const before = quantityIn(document, slug);
  sending = true;
  const done = busy ? markBusy(busy) : () => {};
  hideUndo();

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
        offerUndo(text, name, () => {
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

// ---- Packaging (F33) ----
// A new choice is saved at once, in the background, and the totals of "Hộp của bạn" (#hop-tong), its one-line choice on a
// short window and the phone bar are swapped in from the page the server sends back (the total includes the packaging
// fee). The tiles themselves are not swapped, so focus and the arrow keys stay where they are. Listened for on the document: the section is replaced when the box changes.
// Saves go one at a time, in the order chosen, and a choice already replaced by a newer one is not sent: sent side by
// side, two saves could reach the server in either order and leave saved a packaging that the screen does not show.
let packagingAsked = 0;
let packagingQueue: Promise<void> = Promise.resolve();

// Which choices are off depends on the packaging saved (a cheaper one always can be chosen: Pricing.PackagingFits), so
// after a save each card takes its class, its radio's state and its "Vượt ngân sách" line from the page the server sent.
// The radios stay the same elements. Returns the name of the choice the server saved: a refused one is not it.
function syncPackaging(fresh: Document): string {
  let saved = '';
  for (const card of fresh.querySelectorAll<HTMLLabelElement>('#dong-goi-form .packaging-option')) {
    const old = document.querySelector<HTMLLabelElement>(`#dong-goi-form .packaging-option[for="${CSS.escape(card.htmlFor)}"]`);
    const radio = card.querySelector<HTMLInputElement>('input[type="radio"]');
    const oldRadio = old?.querySelector<HTMLInputElement>('input[type="radio"]');
    if (!old || !radio || !oldRadio) {
      continue;
    }

    old.className = card.className;
    oldRadio.checked = radio.checked;
    oldRadio.disabled = radio.disabled;
    const describedBy = radio.getAttribute('aria-describedby');
    if (describedBy) {
      oldRadio.setAttribute('aria-describedby', describedBy);
    } else {
      oldRadio.removeAttribute('aria-describedby');
    }

    old.querySelector('.packaging-option__over')?.remove();
    const over = card.querySelector('.packaging-option__over');
    if (over) {
      old.append(document.importNode(over, true));
    }

    if (radio.checked) {
      saved = card.querySelector('.packaging-option__name')?.textContent?.trim() ?? '';
    }
  }

  return saved;
}

document.addEventListener('change', (event) => {
  const radio = event.target;
  if (!(radio instanceof HTMLInputElement) || radio.type !== 'radio' || radio.form?.id !== 'dong-goi-form') {
    return;
  }

  const form = radio.form;
  const body = new FormData(form); // the choice as it is now, not as it is when its turn comes
  const asked = ++packagingAsked;
  const done = markBusy(form);
  packagingQueue = packagingQueue.then(async () => {
    if (asked !== packagingAsked) {
      done();
      return; // a newer choice is waiting: this one would only be overwritten
    }

    try {
      const { page: fresh } = await fetchPage(form.action, { method: 'POST', body });
      if (asked === packagingAsked) {
        swap('#hop-tong', fresh);
        swap('.box-pack__line', fresh);
        swap('.box-bar', fresh);
        const name = syncPackaging(fresh);
        const total = document.querySelector('#hop-cua-ban .box-sums__row--total dd')?.textContent?.trim() ?? '';
        announce(`Đã chọn ${name}\nTổng cộng ${total}`);
      }
    } catch {
      // Send it the plain way: the server saves it and the reloaded page shows the choice.
      form.submit();
    } finally {
      done();
    }
  });
});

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

// ---- The phone hint ----
// "Vuốt sang trái…" shows on a phone until the first sideways swipe of a category row, remembered in the browser. With
// storage blocked it shows on every visit, which is harmless.
const HINT_KEY = 'peekbox-row-hint-seen';

function hintSeen(): boolean {
  try {
    return window.localStorage.getItem(HINT_KEY) === '1';
  } catch {
    return false;
  }
}

function wireHint(): void {
  const hint = document.getElementById('vuot-hint');
  if (!hint || hintSeen() || !window.matchMedia('(max-width: 899px)').matches) {
    return;
  }

  hint.hidden = false;
  // After the first swipe the hint goes quiet but keeps its place: taking it out of the page would move every row up under the
  // finger that is swiping (decision 2026-12-01). The next visit does not show it at all.
  const done = (): void => {
    hint.classList.add('is-quiet');
    try {
      window.localStorage.setItem(HINT_KEY, '1');
    } catch {
      // nothing to remember it in
    }
  };
  for (const track of document.querySelectorAll('.item-row [data-row-track]')) {
    track.addEventListener('scroll', done, { once: true, passive: true });
  }
}

wireHint();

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
// A list that scrolls fades only at an edge where more is hidden: the phone's chip row at its sides, the lines of "Hộp của
// bạn" at the top and the bottom. The CSS draws the fade from .has-more-start / .has-more-end.
function updateEdge(element: HTMLElement): void {
  const sideways = element.scrollWidth > element.clientWidth + 1;
  const start = sideways ? element.scrollLeft : element.scrollTop;
  const room = sideways ? element.scrollWidth - element.clientWidth : element.scrollHeight - element.clientHeight;
  element.classList.toggle('has-more-start', start > 1);
  element.classList.toggle('has-more-end', room - start > 1);
}

function updateEdges(): void {
  for (const element of document.querySelectorAll<HTMLElement>('[data-edges]')) {
    updateEdge(element);
  }
}

// Scroll events do not bubble: caught on the way down, for lists swapped in later too.
document.addEventListener('scroll', (event) => {
  if (event.target instanceof HTMLElement && event.target.matches('[data-edges]')) {
    updateEdge(event.target);
  }
}, { capture: true, passive: true });
window.addEventListener('resize', updateEdges);
updateEdges();

// ---- The chip row's nudge ----
// The first time the phone shows the chip row, it slides 64 px to the left and back once, so the buyer sees it scrolls.
// Remembered in the browser; not for visitors who asked for less motion.
const NUDGE_KEY = 'peekbox-chip-nudge-seen';
const chips = document.querySelector<HTMLElement>('.item-filters__chips');

function nudgeSeen(): boolean {
  try {
    return window.localStorage.getItem(NUDGE_KEY) === '1';
  } catch {
    return true;   // nothing to remember it in: no nudge on every visit
  }
}

if (chips && phone.matches && !nudgeSeen() && !window.matchMedia('(prefers-reduced-motion: reduce)').matches && chips.scrollWidth > chips.clientWidth) {
  window.setTimeout(() => {
    chips.scrollTo({ left: 64, behavior: 'smooth' });
    window.setTimeout(() => chips.scrollTo({ left: 0, behavior: 'smooth' }), 450);
    try {
      window.localStorage.setItem(NUDGE_KEY, '1');
    } catch {
      // nothing to remember it in
    }
  }, 600);
}
