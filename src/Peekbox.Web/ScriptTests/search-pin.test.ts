import { afterEach, describe, expect, it, vi } from 'vitest';
import { load, stubMatchMedia } from './support.js';

// On a phone the search box stays under the header while it has words, from the moment its place has gone up under the header
// until the end of the list has too (lib/search-pin.ts). jsdom has no layout, so the places are stubbed.
const html = `
  <header class="site-header"></header>
  <div class="item-filters__search"><div class="search-pin"><label for="item-search">Tìm món</label><input id="item-search" type="search" value="trà"></div></div>
  <section id="ket-qua"></section>`;

// Where the header, the box and the list are, in screen pixels.
function placeThem(headerBottom: number, boxTop: number, listBottom: number): void {
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
    const [top, bottom] = this.classList.contains('site-header') ? [0, headerBottom]
      : this.classList.contains('item-filters__search') ? [boxTop, boxTop + 44]
      : this.id === 'ket-qua' ? [100, listBottom] : [0, 0];
    return { top, bottom, left: 0, right: 0, width: 0, height: bottom - top, x: 0, y: top, toJSON: () => ({}) } as DOMRect;
  });
}

const pinned = (): boolean => document.querySelector('.search-pin')?.classList.contains('is-pinned') === true;

afterEach(() => vi.restoreAllMocks());

describe('builder.ts: the search box under the header', () => {
  it('is pinned while it has words, its place has gone up under the header and the list is still there', async () => {
    vi.spyOn(window, 'requestAnimationFrame').mockImplementation((callback) => { callback(0); return 1; });
    stubMatchMedia(true);
    placeThem(60, 20, 500);
    await load('builder', html);

    expect(pinned()).toBe(true);
    expect(document.querySelector('.search-pin label')?.classList.contains('visually-hidden')).toBe(true);
    expect(document.querySelector<HTMLElement>('.item-filters__search')?.style.height).toBe('44px');   // its place is kept
  });

  it('lets go once the end of the list has gone up under the header too', async () => {
    vi.spyOn(window, 'requestAnimationFrame').mockImplementation((callback) => { callback(0); return 1; });
    stubMatchMedia(true);
    placeThem(60, 20, 40);
    await load('builder', html);

    expect(pinned()).toBe(false);
    expect(document.querySelector<HTMLElement>('.item-filters__search')?.style.height).toBe('');
  });

  it('is never pinned on a screen that is not a phone', async () => {
    vi.spyOn(window, 'requestAnimationFrame').mockImplementation((callback) => { callback(0); return 1; });
    stubMatchMedia(false);
    placeThem(60, 20, 500);
    await load('builder', html);

    expect(pinned()).toBe(false);
  });
});
