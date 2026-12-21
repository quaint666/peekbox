import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { load, stubMatchMedia } from './support.js';

// Taking the last one of an item out of the box shows "Hoàn tác" for a few seconds; pressing it sends the same form again with the
// amount the box had. Only a removal gets it (2 to 1 does not).
const ACTION = 'http://localhost:3000/builder/quantity';
const card = (count: number): string => `
  <li class="item-card" id="mon-tra-sen"><h3 class="item-card__name">Trà sen</h3>
    <div class="item-card__foot"><form class="qty" method="post" action="${ACTION}" role="group">
      <input type="hidden" name="slug" value="tra-sen"><input type="hidden" name="__RequestVerificationToken" value="tok">
      <button type="submit" name="quantity" value="${count - 1}" data-qty-step="minus">−</button><span class="qty__count">${count}</span>
      <button type="submit" name="quantity" value="${count + 1}" data-qty-step="plus">+</button></form></div></li>`;
const empty = `<li class="item-card" id="mon-tra-sen"><h3 class="item-card__name">Trà sen</h3><div class="item-card__foot">
  <form class="qty-add-form" method="post" action="${ACTION}"><input type="hidden" name="slug" value="tra-sen">
  <button type="submit" name="quantity" value="1" data-qty-step="add">Thêm</button></form></div></li>`;
const page = (inner: string): string => `<main>${inner}</main><aside id="hop-cua-ban"><p class="box-sums__row box-sums__row--left">Còn <strong>200.000đ</strong> để chọn thêm món</p></aside>`;
const html = `${page(card(1))}<p id="box-status" role="status"></p>
  <p class="box-toast" id="box-toast" popover="manual" aria-hidden="true"></p>
  <div class="box-toast box-undo" id="box-undo" popover="manual"><span class="box-undo__text"></span><button type="button" class="box-undo__button">Hoàn tác</button></div>`;

const answer = (inner: string): Response =>
  ({ ok: true, status: 200, redirected: true, text: () => Promise.resolve(`<html><body>${page(inner)}</body></html>`) }) as Response;

const shown = new WeakSet<Element>();
const isOpen = (id: string): boolean => shown.has(document.getElementById(id)!);
let fetchMock: ReturnType<typeof vi.spyOn>;

function press(step: 'minus' | 'plus' | 'add'): void {
  const form = document.querySelector<HTMLFormElement>('#mon-tra-sen form')!;
  const button = form.querySelector<HTMLButtonElement>(`[data-qty-step="${step}"]`)!;
  form.dispatchEvent(new SubmitEvent('submit', { bubbles: true, cancelable: true, submitter: button }));
}

async function settle(): Promise<void> {
  await vi.advanceTimersByTimeAsync(0);
  for (let i = 0; i < 10; i++) {
    await Promise.resolve();
  }
}

beforeEach(async () => {
  vi.useFakeTimers();
  stubMatchMedia(false);
  HTMLElement.prototype.showPopover = function showPopover(this: HTMLElement) { shown.add(this); };
  HTMLElement.prototype.hidePopover = function hidePopover(this: HTMLElement) { shown.delete(this); };
  const matches = Element.prototype.matches;
  Element.prototype.matches = function patched(this: Element, selector: string): boolean { return selector === ':popover-open' ? shown.has(this) : matches.call(this, selector); } as typeof Element.prototype.matches;
  fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(answer(empty));
  await load('builder', html);
});
afterEach(() => { vi.useRealTimers(); vi.restoreAllMocks(); });

describe('builder.ts: Hoàn tác after a removal', () => {
  it('shows the card with the words and the button when the last one of an item is taken out', async () => {
    press('minus');
    await settle();

    expect(isOpen('box-undo')).toBe(true);
    expect(isOpen('box-toast')).toBe(false);   // the plain toast stays out: one card, not two
    expect(document.querySelector('.box-undo__text')!.textContent).toBe('Đã bỏ Trà sen khỏi hộp.');   // one line, no money (C6)
    expect(document.querySelector('.box-undo__button')!.getAttribute('aria-label')).toBe('Hoàn tác: đưa Trà sen trở lại hộp');
    await vi.advanceTimersByTimeAsync(60);
    expect(document.getElementById('box-status')!.textContent).toContain('Đã bỏ Trà sen khỏi hộp');   // a screen reader hears it
  });

  it('closes the toast of an earlier add, so it does not peek out from under the card', async () => {
    document.getElementById('box-toast')!.showPopover();
    press('minus');
    await settle();

    expect(isOpen('box-undo')).toBe(true);
    expect(isOpen('box-toast')).toBe(false);
  });

  it('puts the amount the box had back with the same form and the same token, and closes the card', async () => {
    press('minus');
    await settle();
    fetchMock.mockResolvedValue(answer(card(1)));
    document.querySelector<HTMLButtonElement>('.box-undo__button')!.click();
    await settle();

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[1]?.[0]).toBe(ACTION);
    const body = fetchMock.mock.calls[1]?.[1]?.body as FormData;
    expect(body.get('slug')).toBe('tra-sen');
    expect(body.get('quantity')).toBe('1');
    expect(body.get('__RequestVerificationToken')).toBe('tok');
    expect(isOpen('box-undo')).toBe(false);
    expect(document.querySelector('#mon-tra-sen .qty__count')!.textContent).toBe('1');
  });

  it('puts back the amount of a bigger line, not one', async () => {
    // a line of 3 whose control takes the whole line out in one press (the panel's remove button)
    document.body.innerHTML = html.replace(card(1), card(3).replace('value="2" data-qty-step="minus"', 'value="0" data-qty-step="minus"'));
    await load('builder', document.body.innerHTML);
    press('minus');
    await settle();
    expect(isOpen('box-undo')).toBe(true);
    fetchMock.mockResolvedValue(answer(card(3)));
    document.querySelector<HTMLButtonElement>('.box-undo__button')!.click();
    await settle();

    expect((fetchMock.mock.calls.at(-1)?.[1]?.body as FormData).get('quantity')).toBe('3');
  });

  it('is not offered for a step of one (3 to 2) or for an add', async () => {
    fetchMock.mockResolvedValue(answer(card(1)));
    document.body.innerHTML = html.replace(card(1), card(2));
    await load('builder', document.body.innerHTML);
    press('minus');
    await settle();
    expect(isOpen('box-undo')).toBe(false);
    expect(isOpen('box-toast')).toBe(true);   // the plain toast, as before

    document.body.innerHTML = html.replace(card(1), empty);
    await load('builder', document.body.innerHTML);
    fetchMock.mockResolvedValue(answer(card(1)));
    press('add');
    await settle();
    expect(isOpen('box-undo')).toBe(false);
  });

  it('goes away after six seconds, and waits while the pointer or the keyboard is on it', async () => {
    press('minus');
    await settle();
    const undo = document.getElementById('box-undo')!;

    undo.dispatchEvent(new Event('pointerenter'));
    await vi.advanceTimersByTimeAsync(20000);
    expect(isOpen('box-undo')).toBe(true);   // held while the pointer is on it
    undo.dispatchEvent(new Event('pointerleave'));
    await vi.advanceTimersByTimeAsync(5999);
    expect(isOpen('box-undo')).toBe(true);
    await vi.advanceTimersByTimeAsync(2);
    expect(isOpen('box-undo')).toBe(false);
    undo.querySelector<HTMLButtonElement>('.box-undo__button')!.click();   // too late: it does nothing
    await settle();
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('closes when anything else changes in the box', async () => {
    press('minus');
    await settle();
    expect(isOpen('box-undo')).toBe(true);
    fetchMock.mockResolvedValue(answer(card(1)));
    press('add');   // the item came back by hand: the card has nothing left to undo
    await settle();
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(isOpen('box-undo')).toBe(false);
  });

  it('says in a toast when the undo cannot be sent, and does not send a form the plain way', async () => {
    press('minus');
    await settle();
    fetchMock.mockRejectedValue(new Error('offline'));
    const requestSubmit = vi.spyOn(HTMLFormElement.prototype, 'requestSubmit').mockImplementation(() => {});
    document.querySelector<HTMLButtonElement>('.box-undo__button')!.click();
    await settle();

    expect(requestSubmit).not.toHaveBeenCalled();
    expect(document.getElementById('box-toast')!.textContent).toBe('Không hoàn tác được. Hãy bấm “Thêm” ở món đó.');
    expect(isOpen('box-toast')).toBe(true);
  });
});
