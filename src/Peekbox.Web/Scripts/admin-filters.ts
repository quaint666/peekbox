// The filters of the orders and the items screens of the admin (F57, F58). The filters are a plain GET form that works without
// this file (the "Lọc" button shows when there are no scripts). With it, the day, the status and the category answer at once, and
// the search a moment after the last letter typed, with no Enter and no button. The new list is read from the server's own page
// and swapped in place (the parts marked data-live), so the page does not reload, the box keeps the cursor, and the address
// follows, so reload and Back keep the search.

import { fetchPage } from './lib/page.js';

const form = document.querySelector<HTMLFormElement>('form.admin-filters');

// How long after the last letter the search is sent: long enough for a name to be typed, short enough to feel immediate.
const SEARCH_DELAY_MS = 450;

if (form) {
  const search = form.querySelector<HTMLInputElement>('[name="q"]');
  let timer: ReturnType<typeof setTimeout> | undefined;
  let serial = 0;
  let request: AbortController | null = null;

  // Tells a screen reader how many answers came (the list itself is swapped, so it cannot announce itself).
  const status = document.createElement('p');
  status.className = 'visually-hidden';
  status.setAttribute('role', 'status');
  form.after(status);

  const refresh = (): void => {
    clearTimeout(timer);
    request?.abort();
    serial += 1;
    const mine = serial;
    request = new AbortController();

    const url = new URL(form.action, location.href);
    url.search = new URLSearchParams(Array.from(new FormData(form), ([name, value]) => [name, String(value)])).toString();

    fetchPage(url, { signal: request.signal })
      .then(({ page, redirected }) => {
        // Only the newest request may change the page: a slow answer to "tr" must not replace the one for "trần".
        if (mine !== serial) {
          return;
        }

        const parts = Array.from(document.querySelectorAll<HTMLElement>('[data-live]'));
        const fresh = parts.map((part) => page.querySelector<HTMLElement>(`[data-live="${part.dataset.live}"]`));
        if (redirected || fresh.some((part) => part === null)) {
          form.submit();   // not a page we know how to swap: do it the plain way
          return;
        }

        parts.forEach((part, i) => part.replaceWith(fresh[i]!));
        history.replaceState(null, '', url);
        status.textContent = document.querySelector('[data-live="count"]')?.textContent?.trim() ?? '';
      })
      .catch(() => {
        // Cancelled by a newer request: nothing to do. Timed out or the server said no: the plain form gives the answer.
        if (mine === serial) {
          form.submit();
        }
      });
  };

  const soon = (): void => {
    clearTimeout(timer);
    timer = setTimeout(refresh, SEARCH_DELAY_MS);
  };

  // A day picked from the calendar, a status or a category picked from a list.
  form.querySelector('[name="date"]')?.addEventListener('change', refresh);
  form.querySelector('[name="status"]')?.addEventListener('change', refresh);
  form.querySelector('[name="category"]')?.addEventListener('change', refresh);

  // Enter, or the hidden button: the answer now, without leaving the page.
  form.addEventListener('submit', (event) => {
    event.preventDefault();
    refresh();
  });

  // Typing: not while an input method is still building a letter (Vietnamese Telex makes "ê" from "e" and "e"), or the list
  // would change in the middle of a word.
  search?.addEventListener('input', (event) => {
    clearTimeout(timer);
    if ((event as InputEvent).isComposing) {
      return;
    }

    soon();
  });
  search?.addEventListener('compositionend', soon);
  // The × of a search box empties it without an input event in some browsers.
  search?.addEventListener('search', () => {
    if (search.value === '') {
      soon();
    }
  });

  // After the page loads with a search typed, the cursor goes back to the end of it, so typing goes on.
  if (search && search.value !== '' && document.activeElement === document.body && new URLSearchParams(location.search).has('q')) {
    search.focus();
    search.setSelectionRange(search.value.length, search.value.length);
  }
}
