// The fade at the edges of a list that scrolls (2026-12-20): only an edge where more is hidden fades, the phone's chip row
// at its sides, the lines of "Hộp của bạn" at the top and the bottom, the occasion page's budget row. The CSS draws the fade
// from .has-more-start / .has-more-end; a list asks for it with the attribute data-edges.
function updateEdge(element: HTMLElement): void {
  const sideways = element.scrollWidth > element.clientWidth + 1;
  const start = sideways ? element.scrollLeft : element.scrollTop;
  const room = sideways ? element.scrollWidth - element.clientWidth : element.scrollHeight - element.clientHeight;
  element.classList.toggle('has-more-start', start > 1);
  element.classList.toggle('has-more-end', room - start > 1);
}

export function updateEdges(): void {
  for (const element of document.querySelectorAll<HTMLElement>('[data-edges]')) {
    updateEdge(element);
  }
}

// Scroll events do not bubble: caught on the way down, for lists swapped in later too.
export function wireEdges(): void {
  document.addEventListener('scroll', (event) => {
    if (event.target instanceof HTMLElement && event.target.matches('[data-edges]')) {
      updateEdge(event.target);
    }
  }, { capture: true, passive: true });
  window.addEventListener('resize', updateEdges);
  updateEdges();
}
