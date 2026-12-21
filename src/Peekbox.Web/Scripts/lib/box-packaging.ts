// Packaging (F33). A new choice is saved at once, in the background, and the totals of "Hộp của bạn" (#hop-tong), its one-line
// choice on a short window and the phone bar are swapped in from the page the server sends back (the total includes the
// packaging fee). The tiles themselves are not swapped, so focus and the arrow keys stay where they are. Listened for on the
// document: the section is replaced when the box changes.
// Saves go one at a time, in the order chosen, and a choice already replaced by a newer one is not sent: sent side by
// side, two saves could reach the server in either order and leave saved a packaging that the screen does not show.
import { markBusy } from './busy.js';
import { fetchPage } from './page.js';
import { swap } from './swap.js';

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

export function wirePackaging(announce: (text: string) => void): void {
  let asked = 0;
  let queue: Promise<void> = Promise.resolve();

  document.addEventListener('change', (event) => {
    const radio = event.target;
    if (!(radio instanceof HTMLInputElement) || radio.type !== 'radio' || radio.form?.id !== 'dong-goi-form') {
      return;
    }

    const form = radio.form;
    const body = new FormData(form); // the choice as it is now, not as it is when its turn comes
    const mine = ++asked;
    const done = markBusy(form);
    queue = queue.then(async () => {
      if (mine !== asked) {
        done();
        return; // a newer choice is waiting: this one would only be overwritten
      }

      try {
        const { page: fresh } = await fetchPage(form.action, { method: 'POST', body });
        if (mine === asked) {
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
}
