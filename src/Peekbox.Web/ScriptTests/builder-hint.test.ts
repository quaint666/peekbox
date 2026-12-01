import { beforeEach, describe, expect, it, vi } from 'vitest';
import { load, stubMatchMedia } from './support.js';

// The phone's "swipe to see more" hint shows until the first swipe. After it, it goes quiet but keeps its place, so the rows below
// do not jump up under the swiping finger.
const html = `
  <p class="rows-hint" id="vuot-hint" hidden>Vuốt sang trái</p>
  <section class="item-row"><ul data-row-track></ul></section>`;

beforeEach(async () => {
  window.localStorage.clear();
  stubMatchMedia(true);
  vi.restoreAllMocks();
  await load('builder', html);
});

describe('builder.ts: the swipe hint', () => {
  it('shows on a phone, and after the first swipe goes quiet without leaving the page', () => {
    const hint = document.getElementById('vuot-hint')!;
    expect(hint.hidden).toBe(false);

    document.querySelector('[data-row-track]')!.dispatchEvent(new Event('scroll'));

    expect(hint.hidden).toBe(false);   // still in the page: nothing moves
    expect(hint.classList.contains('is-quiet')).toBe(true);
    expect(window.localStorage.getItem('peekbox-row-hint-seen')).toBe('1');
  });
});
