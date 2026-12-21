// The occasion pages (F15), rule 18: the server owns the state, this file only makes it smoother. A budget button and a card
// are real links the server answers (?ngan-sach=..&hop=..). Here a click asks for that same page in the background and swaps in
// the part that changed: the cards and the slip for a budget, only the slip for a card. On a phone a card opens its slip in a
// dialog. Without this file, or if a request fails, the link is simply followed.
import { updateEdges, wireEdges } from './lib/edges.js';
import { fetchPage } from './lib/page.js';

wireEdges();

// Tells the stylesheet this script is running: only then is the slip hidden on a phone (it opens in the dialog). Without it the slip
// stays under the grid, and a card's link jumps to it.
document.querySelector('.occ')?.setAttribute('data-script', '');

const PHONE = '(max-width: 860px)';
const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
const dialog = document.querySelector<HTMLDialogElement>('#occ-dialog');

// The newest request wins: a click while an older one is still on its way cancels the older one.
let pending: AbortController | null = null;

function plainClick(event: MouseEvent): boolean {
  return event.button === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey;
}

// The links of the current page that the fetched page marks with aria-current (matched by address).
function mark(selector: string, fresh: Document): void {
  const chosen = new Set(Array.from(fresh.querySelectorAll<HTMLAnchorElement>(`${selector}[aria-current]`)).map((link) => link.getAttribute('href')));
  for (const link of document.querySelectorAll<HTMLAnchorElement>(selector)) {
    if (chosen.has(link.getAttribute('href'))) {
      link.setAttribute('aria-current', 'true');
    } else {
      link.removeAttribute('aria-current');
    }
  }
}

// Replaces one part of the page by the same part of the fetched page. False when either is missing.
function swap(selector: string, fresh: Document): boolean {
  const current = document.querySelector(selector);
  const replacement = fresh.querySelector(selector);
  if (!current || !replacement) {
    return false;
  }

  current.replaceWith(document.importNode(replacement, true));
  return true;
}

async function load(link: HTMLAnchorElement): Promise<Document | null> {
  pending?.abort();
  const mine = new AbortController();
  pending = mine;
  try {
    return (await fetchPage(link.href, { signal: mine.signal })).page;
  } catch {
    // Cancelled by a newer click: that one carries on. Any other failure: follow the link.
    if (!mine.signal.aborted) {
      window.location.assign(link.href);
    }

    return null;
  }
}

// After a budget is chosen the cards may be far above the visible part: the grid starts right under the budget bar.
function showGridUnderBar(): void {
  const bar = document.querySelector<HTMLElement>('.occ-budget');
  const grid = document.querySelector<HTMLElement>('.occ-grid');
  if (!bar || !grid) {
    return;
  }

  const gap = grid.getBoundingClientRect().top - bar.getBoundingClientRect().bottom;
  if (gap < 0) {
    window.scrollBy({ top: gap - parseFloat(getComputedStyle(bar).marginBottom || '0'), behavior: reduceMotion.matches ? 'auto' : 'smooth' });
  }
}

async function chooseBudget(link: HTMLAnchorElement): Promise<void> {
  const fresh = await load(link);
  if (!fresh || !swap('#occ-pick', fresh)) {
    return;
  }

  mark('a.occ-budget__link', fresh);
  window.history.replaceState(null, '', link.href);
  showGridUnderBar();
}

// The slip of the card that was clicked. Moved into the dialog on a phone, and back when the dialog closes, so no id is
// ever on the page twice.
let home: { parent: Element; next: Node | null } | null = null;

function openDialog(opener: HTMLElement): void {
  const slip = document.querySelector<HTMLElement>('#occ-slip');
  if (!dialog || !slip || !slip.parentElement) {
    return;
  }

  home = { parent: slip.parentElement, next: slip.nextSibling };
  dialog.prepend(slip);
  dialog.addEventListener('close', () => {
    if (home) {
      home.parent.insertBefore(slip, home.next);
      home = null;
    }

    opener.focus();
  }, { once: true });
  dialog.showModal();
}

async function chooseCard(link: HTMLAnchorElement): Promise<void> {
  const fresh = await load(link);
  if (!fresh || !swap('#occ-slip', fresh)) {
    return;
  }

  mark('a.occ-card', fresh);
  window.history.replaceState(null, '', link.href);
  if (window.matchMedia(PHONE).matches) {
    openDialog(link);
  }
}

document.addEventListener('click', (event) => {
  const target = event.target instanceof Element ? event.target : null;
  const budget = target?.closest<HTMLAnchorElement>('a.occ-budget__link');
  const card = target?.closest<HTMLAnchorElement>('a.occ-card');
  const link = budget ?? card;
  if (!link || !plainClick(event)) {
    return;
  }

  event.preventDefault();
  void (budget ? chooseBudget(budget) : chooseCard(card!));
});

// "Đóng", and a click on the backdrop (the dialog itself, outside its slip). Escape is the dialog's own.
dialog?.addEventListener('click', (event) => {
  const target = event.target instanceof Element ? event.target : null;
  if (target === dialog || target?.closest('[data-close]')) {
    dialog.close();
  }
});

updateEdges();
