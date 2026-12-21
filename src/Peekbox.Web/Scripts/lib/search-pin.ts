// The search box stays under the header on a phone while it has words or the cursor, from the moment its place has gone up
// under the header until the end of the list has too (the CSS is .search-pin.is-pinned). The box keeps its place in the page
// with a height, so pinning moves nothing else.

export interface SearchPin {
  // The pinned part of the field (also what the suggestions hang from); null when the page has none.
  element: HTMLElement | null;
  isPinned(): boolean;
  schedule(): void;
}

export function wireSearchPin(search: HTMLElement | null, phone: MediaQueryList): SearchPin {
  const field = document.querySelector<HTMLElement>('.item-filters__search');
  const element = field?.querySelector<HTMLElement>('.search-pin') ?? null;
  let frame = 0;

  function isPinned(): boolean {
    return element?.classList.contains('is-pinned') === true;
  }

  function setPinned(on: boolean): void {
    if (!field || !element || on === isPinned()) {
      return;
    }

    if (on) {
      field.style.height = `${field.getBoundingClientRect().height}px`;
    }

    element.classList.toggle('is-pinned', on);
    element.querySelector('label')?.classList.toggle('visually-hidden', on);
    if (!on) {
      field.style.height = '';
    }
  }

  function update(): void {
    frame = 0;
    const header = document.querySelector('.site-header');
    const results = document.getElementById('ket-qua');
    if (!field || !(search instanceof HTMLInputElement) || !header || !results || !phone.matches) {
      setPinned(false);
      return;
    }

    const top = header.getBoundingClientRect().bottom;
    const used = search.value !== '' || document.activeElement === search;
    setPinned(used && field.getBoundingClientRect().top < top && results.getBoundingClientRect().bottom > top);
  }

  function schedule(): void {
    if (frame === 0) {
      frame = window.requestAnimationFrame(update);
    }
  }

  window.addEventListener('scroll', schedule, { passive: true });
  window.addEventListener('resize', schedule);
  phone.addEventListener('change', schedule);
  if (search instanceof HTMLInputElement) {
    search.addEventListener('focus', schedule);
    search.addEventListener('blur', schedule);
    search.addEventListener('input', schedule);
    schedule();
  }

  return { element, isPinned, schedule };
}
