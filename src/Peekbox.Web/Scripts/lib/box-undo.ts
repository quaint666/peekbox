// Undo after a removal (wave 5). Taking the last one of an item out of the box ("−" at 1) shows a card with "Hoàn tác" for a few
// seconds; it sends the same form again with the amount the box had. Only a removal gets it: a step of one is as easy to take
// back with "+". The card stays while the pointer or the keyboard is on it, so a slow hand is not run out of time. For a
// keyboard visitor the item's own "Thêm" button (focus goes back to it) is the way back, and it is as short.
import type { Say } from './box-say.js';

const SHOWN_FOR_MS = 6000;

export interface Undo {
  offer(text: string, name: string, restore: () => void): void;
  hide(): void;
}

export function createUndo(say: Pick<Say, 'showToast' | 'hideToast'>): Undo {
  const card = document.getElementById('box-undo');
  const cardText = card?.querySelector<HTMLElement>('.box-undo__text') ?? null;
  const button = card?.querySelector<HTMLButtonElement>('.box-undo__button') ?? null;
  let timer = 0;
  let restoreWith: (() => void) | null = null;

  function hide(): void {
    window.clearTimeout(timer);
    restoreWith = null;
    if (card?.matches(':popover-open')) {
      card.hidePopover();
    }
  }

  function armTimer(): void {
    window.clearTimeout(timer);
    timer = window.setTimeout(hide, SHOWN_FOR_MS);
  }

  function offer(text: string, name: string, restore: () => void): void {
    if (!card || !cardText || !button) {
      say.showToast(text);
      return;
    }

    // The toast of an earlier add sits at the same place and would peek out from under the card.
    say.hideToast();
    cardText.textContent = text;
    button.setAttribute('aria-label', `Hoàn tác: đưa ${name} trở lại hộp`);
    restoreWith = restore;
    if (card.matches(':popover-open')) {
      card.hidePopover();
    }
    card.showPopover();
    armTimer();
  }

  card?.addEventListener('pointerenter', () => window.clearTimeout(timer));
  card?.addEventListener('focusin', () => window.clearTimeout(timer));
  card?.addEventListener('pointerleave', armTimer);
  card?.addEventListener('focusout', armTimer);
  button?.addEventListener('click', () => {
    const restore = restoreWith;
    hide();
    restore?.();
  });

  return { offer, hide };
}
