// Replaces old with its twin from the new page (same selector), adds it after `after` when it is new, or removes it.
export function swap(selector: string, fresh: Document, after?: Element | null): void {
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
