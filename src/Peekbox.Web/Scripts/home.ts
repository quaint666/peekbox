// The home page: the row of ready hampers (lib/rows.ts), the numbers on the open hamper and the three commitments.
// Without this script the row still scrolls, the hamper and its list are complete, and the first picture shows.

import { wireRows } from './lib/rows.js';

wireRows(document);

// The number on the photo and its line in the list light up together.
const stage = document.querySelector<HTMLElement>('[data-stage]');
if (stage) {
  const light = (event: Event): void => {
    const hot = event.target instanceof Element ? event.target.closest<HTMLElement>('[data-hot]')?.dataset['hot'] : undefined;
    const on = event.type === 'pointerover';
    if (hot === undefined) return;
    stage.querySelectorAll(`[data-hot="${hot}"]`).forEach((element) => element.classList.toggle('is-hot', on));
  };
  stage.addEventListener('pointerover', light);
  stage.addEventListener('pointerout', light);
}

// Pointing at, focusing or pressing a commitment shows its picture.
const points = document.querySelectorAll<HTMLButtonElement>('[data-point]');
const shots = document.querySelectorAll<HTMLImageElement>('[data-shot]');

function show(index: string | undefined): void {
  points.forEach((point) => {
    const on = point.dataset['point'] === index;
    point.classList.toggle('is-on', on);
    point.setAttribute('aria-pressed', String(on));
  });
  shots.forEach((shot) => shot.classList.toggle('is-on', shot.dataset['shot'] === index));
}

points.forEach((point) => {
  for (const type of ['pointerenter', 'focus', 'click']) {
    point.addEventListener(type, () => show(point.dataset['point']));
  }
});
