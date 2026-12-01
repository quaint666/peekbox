import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { load, stubMatchMedia } from './support.js';

// "Chọn nhanh": a tile fills the budget box in place. What it has to say (the budget in use is still the saved one) is a toast, not
// a note in the card: a note appearing in the flow pushed the whole page down.
const html = `
  <form><input id="budget" name="budget" value="900.000">
    <p class="alert alert--warn budget-card__unsaved" id="chua-luu" role="status" hidden></p>
    <div id="chon-nhanh" popover="manual">
      <a class="picker-tile picker-tile--amount" href="/builder?chon=300000" data-amount="300.000" data-note="Chưa lưu: ngân sách đang dùng vẫn là 900.000đ. Bấm Lưu để dùng 300.000đ.">300.000đ</a>
    </div></form>
  <p class="box-toast" id="box-toast" popover="manual" aria-hidden="true"></p><p id="box-status" role="status"></p>`;

const shown = new WeakSet<Element>();   // which popovers are showing, as the browser would keep it
const isOpen = (id: string): boolean => shown.has(document.getElementById(id)!);

beforeEach(async () => {
  vi.useFakeTimers();
  stubMatchMedia(false);
  HTMLElement.prototype.showPopover = function showPopover(this: HTMLElement) { shown.add(this); };
  HTMLElement.prototype.hidePopover = function hidePopover(this: HTMLElement) { shown.delete(this); };
  const matches = Element.prototype.matches;
  Element.prototype.matches = function patched(this: Element, selector: string): boolean { return selector === ':popover-open' ? shown.has(this) : matches.call(this, selector); } as typeof Element.prototype.matches;
  await load('builder', html);
});
afterEach(() => { vi.useRealTimers(); vi.restoreAllMocks(); });

describe('builder.ts: a quick budget amount', () => {
  it('fills the box and answers with a toast, and puts nothing in the flow of the card', () => {
    const tile = document.querySelector<HTMLAnchorElement>('a.picker-tile--amount')!;
    const click = new MouseEvent('click', { bubbles: true, cancelable: true });
    tile.dispatchEvent(click);

    expect(click.defaultPrevented).toBe(true);   // no navigation
    expect(document.querySelector<HTMLInputElement>('#budget')!.value).toBe('300.000');
    expect(document.getElementById('box-toast')!.textContent).toBe('Chưa lưu: ngân sách đang dùng vẫn là 900.000đ. Bấm Lưu để dùng 300.000đ.');
    expect(isOpen('box-toast')).toBe(true);
    expect(document.getElementById('chua-luu')!.hidden).toBe(true);   // the note stays out of the page
    vi.advanceTimersByTime(60);
    expect(document.getElementById('box-status')!.textContent).toContain('Chưa lưu');   // and a screen reader hears it
    expect(tile.getAttribute('aria-current')).toBe('true');
  });
});
