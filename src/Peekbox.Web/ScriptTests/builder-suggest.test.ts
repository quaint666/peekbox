import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { load, stubMatchMedia } from './support.js';

// The suggestion list under the search field (F17). The server renders it hidden in each search answer; the script copies
// it, shows it while the field is in use, and follows its links in the background.
const BASE = 'http://localhost:3000/builder/chon-mon';
const list = (name: string): string => `
  <div class="sug-box" id="goi-y" hidden data-say="2 gợi ý, bấm mũi tên xuống để chọn."><ul>
    <li><a class="sug-box__row" href="${BASE}?q=${encodeURIComponent(name)}&amp;sort=price#chon-mon"><span>${name}</span></a></li>
    <li><a class="sug-box__row" href="${BASE}?category=banh&amp;sort=price#chon-mon"><span>Bánh</span></a></li></ul>
    <button type="button" class="sug-box__more" tabindex="-1" aria-hidden="true" hidden>Xem thêm gợi ý</button></div>`;
const results = `<div id="ket-qua"><p class="items__count"><span>3 món</span></p></div>`;
const html = `
  <form class="item-filters" action="${BASE}" method="get">
    <div class="item-filters__search"><div class="search-pin"><div class="search-input"><input id="item-search" name="q" type="search"></div></div></div>
    <input type="checkbox" name="fit" value="true" checked><input type="checkbox" name="price" value="a" checked>
    <input type="hidden" name="category" value="tra"><input type="hidden" name="sort" value="price">
  </form>
  <button type="button" id="elsewhere">elsewhere</button>
  ${results}<p id="box-status" role="status"></p>`;
const answer = (suggest: string): Response =>
  ({ ok: true, status: 200, redirected: false, text: () => Promise.resolve(`<html><body>${suggest}${results}</body></html>`) }) as Response;

let fetchMock: ReturnType<typeof vi.spyOn>;
const field = (): HTMLInputElement => document.getElementById('item-search') as HTMLInputElement;
const box = (): HTMLElement | null => document.getElementById('goi-y');
const shown = (): boolean => box() !== null && !box()!.hidden;
const rows = (): HTMLAnchorElement[] => Array.from(document.querySelectorAll<HTMLAnchorElement>('.sug-box__row'));
const more = (): HTMLButtonElement => document.querySelector<HTMLButtonElement>('.sug-box__more')!;

async function type(text: string): Promise<void> {
  field().focus();
  field().value = text;
  field().dispatchEvent(new InputEvent('input', { bubbles: true }));
  await vi.advanceTimersByTimeAsync(300);
}

function key(on: Element, name: string): KeyboardEvent {
  const event = new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true });
  on.dispatchEvent(event);
  return event;
}

function click(on: Element): MouseEvent {
  const event = new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 });
  on.dispatchEvent(event);
  return event;
}

// jsdom has no layout: the list's sizes are set by hand.
function size(height: number, content: number): void {
  Object.defineProperty(box()!, 'clientHeight', { configurable: true, value: height });
  Object.defineProperty(box()!, 'scrollHeight', { configurable: true, value: content });
}

beforeEach(async () => {
  vi.useFakeTimers();
  stubMatchMedia(false);
  fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(() => Promise.resolve(answer(list('Bánh gừng'))));
  await load('builder', html);
});
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
  window.history.replaceState(null, '', '/');
});

describe('builder.ts: the suggestion list', () => {
  it('comes from the search answer, shows while the field has focus and is announced', async () => {
    await type('banh');

    expect(shown()).toBe(true);
    expect(box()!.previousElementSibling?.className).toBe('search-input');
    await vi.advanceTimersByTimeAsync(60);
    expect(document.getElementById('box-status')!.textContent).toBe('3 món 2 gợi ý, bấm mũi tên xuống để chọn.');

    (document.getElementById('elsewhere') as HTMLElement).focus();
    expect(shown()).toBe(false);
    field().focus();
    expect(shown()).toBe(true);
  });

  it('goes when an answer has none, and at once when the field is emptied', async () => {
    await type('banh');
    fetchMock.mockImplementation(() => Promise.resolve(answer('')));
    await type('banhx');
    expect(box()).toBeNull();

    fetchMock.mockImplementation(() => Promise.resolve(answer(list('Bánh gừng'))));
    await type('banh');
    field().value = '';
    field().dispatchEvent(new InputEvent('input', { bubbles: true }));
    expect(shown()).toBe(false);
  });

  it('is away while a letter is being composed (Telex)', async () => {
    await type('banh');
    field().dispatchEvent(new CompositionEvent('compositionstart', { bubbles: true }));
    expect(shown()).toBe(false);
    field().dispatchEvent(new InputEvent('input', { bubbles: true, isComposing: true }));
    expect(shown()).toBe(false);
    field().dispatchEvent(new CompositionEvent('compositionend', { bubbles: true }));
    await vi.advanceTimersByTimeAsync(300);
    expect(shown()).toBe(true);
  });

  it('arrows move from the field through the links and back', async () => {
    await type('banh');

    expect(key(field(), 'ArrowDown').defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(rows()[0]);
    expect(shown()).toBe(true);
    key(rows()[0]!, 'ArrowDown');
    expect(document.activeElement).toBe(rows()[1]);
    key(rows()[1]!, 'ArrowDown');
    expect(document.activeElement).toBe(rows()[1]);
    key(rows()[1]!, 'ArrowUp');
    key(rows()[0]!, 'ArrowUp');
    expect(document.activeElement).toBe(field());
  });

  it('Escape closes the list and keeps the words; a second Escape is left to the browser', async () => {
    await type('banh');
    key(field(), 'ArrowDown');

    expect(key(rows()[0]!, 'Escape').defaultPrevented).toBe(true);
    expect(shown()).toBe(false);
    expect(document.activeElement).toBe(field());
    expect(field().value).toBe('banh');
    expect(key(field(), 'Escape').defaultPrevented).toBe(false);
  });

  it('Enter closes it', async () => {
    await type('banh');
    key(field(), 'Enter');
    await vi.advanceTimersByTimeAsync(10);
    expect(shown()).toBe(false);
  });

  it('picking an item searches its link with the ticks cleared, and gives the field focus', async () => {
    await type('banh');
    fetchMock.mockClear();
    key(field(), 'ArrowDown');

    expect(click(rows()[0]!).defaultPrevented).toBe(true);
    expect(shown()).toBe(false);
    expect(field().value).toBe('Bánh gừng');
    expect(document.activeElement).toBe(field());
    expect(document.querySelectorAll('input[type="checkbox"]:checked')).toHaveLength(0);
    expect(document.querySelector<HTMLInputElement>('input[name="category"]')!.value).toBe('');
    await vi.advanceTimersByTimeAsync(10);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(String(fetchMock.mock.calls[0]?.[0])).toContain('?q=B%C3%A1nh%20g%E1%BB%ABng&sort=price');
    expect(window.location.search).toBe('?q=B%C3%A1nh%20g%E1%BB%ABng&sort=price');
    expect(shown()).toBe(false);   // the answer's own list stays closed until the words change
  });

  it('picking a category empties the field and keeps the ticks', async () => {
    await type('banh');
    click(rows()[1]!);

    expect(field().value).toBe('');
    expect(document.querySelector<HTMLInputElement>('input[name="category"]')!.value).toBe('banh');
    expect(document.querySelectorAll('input[type="checkbox"]:checked')).toHaveLength(2);
  });

  it('follows the link the plain way when the background request fails', async () => {
    await type('banh');
    fetchMock.mockRejectedValue(new Error('offline'));
    const followed: boolean[] = [];
    document.addEventListener('click', (event) => followed.push(!event.defaultPrevented));
    click(rows()[0]!);
    await vi.advanceTimersByTimeAsync(10);

    expect(followed).toEqual([false, true]);
  });

  it('offers more only while rows are out of sight, and scrolls one window less a row', async () => {
    await type('banh');
    const resize = (): boolean => window.dispatchEvent(new Event('resize'));

    size(264, 200);
    resize();
    expect(more().hidden).toBe(true);

    size(264, 500);
    const scrollBy = vi.fn();
    box()!.scrollBy = scrollBy;
    resize();
    expect(more().hidden).toBe(false);
    click(more());
    expect(scrollBy).toHaveBeenCalledWith({ top: 220 });

    box()!.scrollTop = 236;
    box()!.dispatchEvent(new Event('scroll'));
    expect(more().hidden).toBe(true);
    box()!.scrollTop = 100;
    box()!.dispatchEvent(new Event('scroll'));
    expect(more().hidden).toBe(false);
  });

  it('a press inside the list does not take focus from the field', async () => {
    await type('banh');
    const press = new MouseEvent('mousedown', { bubbles: true, cancelable: true });
    more().dispatchEvent(press);
    expect(press.defaultPrevented).toBe(true);
  });
});
