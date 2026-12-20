// The suggestion list under step 2's search field (F17). Each search answer carries it (#goi-y), rendered hidden by the
// server with plain links; this file copies it in, shows it while the field or the list is in use, and follows its links
// through the page's own live search. The page works without it (rule 18).

export interface SuggestionPage {
  pin: HTMLElement;          // .search-pin: the field and the list
  field: HTMLInputElement;
  form: HTMLFormElement;     // the filter form the next search is built from
  search: (onFail: () => void, address: URL) => void;
  swap: (selector: string, fresh: Document, after?: Element | null) => void;
}

// apply() takes the list from a new answer and returns what a screen reader should hear about it.
export function wireSuggestions({ pin, field, form, search, swap }: SuggestionPage): { apply: (fresh: Document) => string } {
  let dismissed = false;   // picked, Enter or Escape: stays closed until the words change
  let composing = false;

  const suggestList = (): HTMLElement | null => document.getElementById('goi-y');

  // "Xem thêm gợi ý" only while rows are out of sight below.
  function syncMore(): void {
    const list = suggestList();
    const more = list?.querySelector<HTMLButtonElement>('.sug-box__more');
    if (list && more && !list.hidden) {
      more.hidden = list.scrollTop + list.clientHeight >= list.scrollHeight - 2;
    }
  }

  function syncSuggestions(): void {
    const list = suggestList();
    if (!list) {
      return;
    }

    list.hidden = dismissed || composing || field.value === '' || !pin.contains(document.activeElement);
    syncMore();
  }

  function dismissSuggestions(): void {
    dismissed = true;
    syncSuggestions();
  }

  // Puts the answer's list in place of the old one; returns what a screen reader should hear about it.
  function apply(fresh: Document): string {
    const inside = suggestList()?.contains(document.activeElement) === true;
    swap('#goi-y', fresh, pin.querySelector('.search-input'));
    if (inside) {
      field.focus();
    }

    syncSuggestions();
    const list = suggestList();
    return list && !list.hidden ? (list.dataset['say'] ?? '') : '';
  }

  // A picked suggestion: the form is made to say what its link says (so the next letter keeps it), then the link is searched
  // like any words. An item's link has every tick cleared; a category's keeps them and has no words.
  function pick(link: HTMLAnchorElement): void {
    const address = new URL(link.href);
    address.hash = '';
    field.value = address.searchParams.get('q') ?? '';
    const category = form.querySelector<HTMLInputElement>('input[name="category"]');
    if (category) {
      category.value = address.searchParams.get('category') ?? '';
    }

    if (!address.searchParams.has('category')) {
      for (const tick of form.querySelectorAll<HTMLInputElement>('input[name="fit"], input[name="price"], input[name="brand"], input[name="origin"]')) {
        tick.checked = false;
      }
    }

    dismissSuggestions();
    field.focus();
    search(() => {
      link.dataset['plain'] = 'true';
      link.click();
    }, address);
  }

  pin.addEventListener('focusin', syncSuggestions);
  pin.addEventListener('focusout', (event) => {
    const list = suggestList();
    if (list && !(event.relatedTarget instanceof Node && pin.contains(event.relatedTarget))) {
      list.hidden = true;
    }
  });
  // A press inside the list keeps the field focused (and the phone's keyboard open); Safari would otherwise blur it before
  // the click. A press on the list's own scroll bar is left alone.
  pin.addEventListener('mousedown', (event) => {
    const list = suggestList();
    if (list && event.target instanceof Node && list.contains(event.target) && (event.target !== list || event.offsetX < list.clientWidth)) {
      event.preventDefault();
    }
  });
  pin.addEventListener('click', (event) => {
    const list = suggestList();
    const target = event.target instanceof Element ? event.target : null;
    if (!list || !target) {
      return;
    }

    if (target.closest('.sug-box__more')) {
      const row = list.querySelector<HTMLElement>('.sug-box__row')?.offsetHeight || 44;
      list.scrollBy({ top: list.clientHeight - row });
      return;
    }

    const link = target.closest<HTMLAnchorElement>('.sug-box__row');
    if (link && link.dataset['plain'] !== 'true' && event.button === 0 && !event.ctrlKey && !event.metaKey && !event.shiftKey) {
      event.preventDefault();
      pick(link);
    }
  });
  pin.addEventListener('keydown', (event) => {
    const list = suggestList();
    if (event.key === 'Enter' && event.target === field && !event.isComposing) {
      dismissSuggestions();
      return;
    }

    if (!list || list.hidden) {
      return;
    }

    if (event.key === 'Escape') {
      event.preventDefault();   // the browser would empty the field: with the list open, Escape only closes the list
      field.focus();
      dismissSuggestions();
    } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      const rows = Array.from(list.querySelectorAll<HTMLElement>('.sug-box__row'));
      const at = rows.indexOf(document.activeElement as HTMLElement);
      const next = event.key === 'ArrowDown' ? rows[Math.min(at + 1, rows.length - 1)] : at > 0 ? rows[at - 1] : field;
      next?.focus();
    }
  });
  pin.addEventListener('scroll', syncMore, { capture: true, passive: true });   // the list's scroll does not bubble
  window.addEventListener('resize', syncMore);
  field.addEventListener('input', () => {
    dismissed = false;
    syncSuggestions();
  });
  field.addEventListener('search', syncSuggestions);   // the × of the field
  field.addEventListener('compositionstart', () => {
    composing = true;
    syncSuggestions();
  });
  field.addEventListener('compositionend', () => {
    composing = false;
  });

  return { apply };
}
