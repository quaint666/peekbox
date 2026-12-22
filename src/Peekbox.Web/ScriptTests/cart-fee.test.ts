import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { load } from './support.js';

// The cart's ward menu: a chosen ward asks for the same page and only the numbers are swapped in, never the menu itself.
const page = (fee: string, total: string, selected = ''): string => `
  <aside class="cart-summary">
    <form class="cart-ward" id="cart-ward-form" method="get" action="http://localhost:3000/cart">
      <select id="cart-ward" name="ward"><option value="">Chọn phường</option><option value="3"${selected === '3' ? ' selected' : ''}>A</option><option value="7"${selected === '7' ? ' selected' : ''}>B</option></select></form>
    <dl class="cart-sums cart-fee"><div><dt>Phí giao hàng</dt><dd>${fee}</dd></div></dl>
    <div class="cart-end"><p class="cart-total"><strong>${total}</strong></p></div></aside>
  <div class="cart-bar"><p class="cart-total"><strong>${total}</strong></p></div>`;

let requests: string[] = [];
let plain = 0;
let respond: (url: string) => Promise<Response>;
const ok = (html: string, redirected = false): Promise<Response> => Promise.resolve({ ok: true, redirected, text: () => Promise.resolve(html) } as Response);

async function setup(): Promise<void> {
  vi.useFakeTimers();
  requests = [];
  plain = 0;
  respond = () => ok(page('25.000đ', '485.000đ', '3'));
  vi.stubGlobal('fetch', (url: URL) => { requests.push(String(url)); return respond(String(url)); });
  await load('cart-fee', page('Chọn phường để xem', '460.000đ'));
  document.querySelector<HTMLFormElement>('form')!.submit = (() => { plain += 1; }) as HTMLFormElement['submit'];
}

const menu = (): HTMLSelectElement => document.querySelector<HTMLSelectElement>('#cart-ward')!;
const money = (): string[] => [...document.querySelectorAll('.cart-total strong')].map((e) => e.textContent ?? '');

async function settle(ms = 0): Promise<void> {
  await vi.advanceTimersByTimeAsync(ms);
  for (let i = 0; i < 10; i++) {
    await Promise.resolve();
  }
}

function choose(value: string): void {
  menu().value = value;
  menu().dispatchEvent(new Event('change', { bubbles: true }));
}

beforeEach(setup);
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); history.replaceState(null, '', '/'); });

describe('cart-fee.ts: the ward menu in the cart', () => {
  it('asks at once for a choice made with the pointer and swaps in the fee, the total and the bar, but not the menu', async () => {
    const before = menu();
    menu().dispatchEvent(new Event('pointerdown'));
    choose('3');
    await settle();

    expect(requests).toEqual(['http://localhost:3000/cart?ward=3']);
    expect(document.querySelector('.cart-fee dd')!.textContent).toBe('25.000đ');
    expect(money()).toEqual(['485.000đ', '485.000đ']);   // the summary's and the phone bar's
    expect(menu()).toBe(before);                         // the very same element: focus and the open list are not lost
    expect(menu().value).toBe('3');
    expect(location.search).toBe('?ward=3');             // reload keeps the choice
    expect(plain).toBe(0);
  });

  it('waits for the keys to stop when the choice is made with the keyboard, and asks once', async () => {
    menu().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    choose('3');
    await settle(200);
    choose('7');
    await settle(399);
    expect(requests).toHaveLength(0);
    await settle(2);
    expect(requests).toEqual(['http://localhost:3000/cart?ward=7']);
  });

  it('choosing "Chọn phường" again asks for the page without a ward', async () => {
    menu().dispatchEvent(new Event('pointerdown'));
    choose('');
    await settle();
    expect(requests).toEqual(['http://localhost:3000/cart']);
  });

  it('lets only the newest answer change the page', async () => {
    const slow: Array<(r: Response) => void> = [];
    respond = () => new Promise<Response>((resolve) => { slow.push(resolve); });
    menu().dispatchEvent(new Event('pointerdown'));
    choose('3');
    choose('7');
    await settle();
    expect(slow).toHaveLength(2);

    slow[1]!({ ok: true, redirected: false, text: () => Promise.resolve(page('35.000đ', '495.000đ', '7')) } as Response);
    await settle();
    slow[0]!({ ok: true, redirected: false, text: () => Promise.resolve(page('25.000đ', '485.000đ', '3')) } as Response);
    await settle();

    expect(money()[0]).toBe('495.000đ');
  });

  it('sends the form the plain way when the request fails, and leaves the page when the box changed under it', async () => {
    respond = () => Promise.reject(new Error('offline'));
    menu().dispatchEvent(new Event('pointerdown'));
    choose('3');
    await settle();
    expect(plain).toBe(1);

    respond = () => ok(page('0đ', '1đ'), true);   // a redirected answer is another page, even when it looks like this one
    choose('7');
    await settle();
    expect(plain).toBe(1);                      // a redirect is not a failure: nothing sent, nothing swapped
    expect(money()[0]).toBe('460.000đ');
  });

  it('answers Enter on the form in place', async () => {
    const submit = new Event('submit', { bubbles: true, cancelable: true });
    document.querySelector('form')!.dispatchEvent(submit);
    await settle();
    expect(submit.defaultPrevented).toBe(true);
    expect(requests).toHaveLength(1);
  });

  it('does nothing on a page without the form', async () => {
    await load('cart-fee', '<p>no cart</p>');
    expect(document.body.textContent).toBe('no cart');
  });
});
