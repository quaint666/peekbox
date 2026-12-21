// Two first-visit hints for a phone, each remembered in the browser. With storage blocked the swipe hint shows on every
// visit, which is harmless, and the chip nudge never shows.

const HINT_KEY = 'peekbox-row-hint-seen';
const NUDGE_KEY = 'peekbox-chip-nudge-seen';

function hintSeen(): boolean {
  try {
    return window.localStorage.getItem(HINT_KEY) === '1';
  } catch {
    return false;
  }
}

// "Vuốt sang trái…" shows on a phone until the first sideways swipe of a category row. Called again after the list is swapped.
export function wireHint(): void {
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

function nudgeSeen(): boolean {
  try {
    return window.localStorage.getItem(NUDGE_KEY) === '1';
  } catch {
    return true;   // nothing to remember it in: no nudge on every visit
  }
}

// The first time the phone shows the chip row, it slides 64 px to the left and back once, so the buyer sees it scrolls.
// Not for visitors who asked for less motion.
export function nudgeChips(phone: MediaQueryList): void {
  const chips = document.querySelector<HTMLElement>('.item-filters__chips');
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
}
