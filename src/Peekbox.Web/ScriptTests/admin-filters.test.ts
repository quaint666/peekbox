import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { load } from './support.js';

// The filters of the orders and the items screens (F57, F58): the list is swapped in place, with no reload, when the day, the
// status or the category changes, and a moment after the last letter in the search box, never while an input method is still
// building a letter. A failed request falls back to sending the form the plain way.
const page = (count: string, rows: string): string => `
  <p data-live="count">${count}</p>
  <div data-live="days"><a href="/x">Hôm nay</a></div>
  <form class="admin-filters" method="get" action="/admin/orders">
    <input name="date" type="date" value="2027-01-15">
    <select name="status"><option value="">Tất cả</option><option value="new">Mới</option></select>
    <select name="category"><option value="">Tất cả</option><option value="tra">Trà</option></select>
    <input name="q" type="search" value="">
  </form>
  <div data-live="body">${rows}</div>`;

const first = page('Mọi ngày giao: 3 đơn', '<ul><li>a</li><li>b</li><li>c</li></ul>');
const answer = page('Mọi ngày giao: 1 đơn', '<ul><li>only</li></ul>');

let requests: string[] = [];
let plain = 0;
let respond: (url: string) => Promise<Response>;

const ok = (html: string): Promise<Response> => Promise.resolve({ ok: true, redirected: false, text: () => Promise.resolve(html) } as Response);

async function setup(): Promise<void> {
  vi.useFakeTimers();
  requests = [];
  plain = 0;
  respond = () => ok(answer);
  vi.stubGlobal('fetch', (url: URL) => {
    requests.push(String(url));
    return respond(String(url));
  });
  await load('admin-filters', first);
  document.querySelector<HTMLFormElement>('form')!.submit = (() => { plain += 1; }) as HTMLFormElement['submit'];
}

const field = (name: string): HTMLInputElement => document.querySelector<HTMLInputElement>(`[name="${name}"]`)!;
const rows = (): number => document.querySelectorAll('[data-live="body"] li').length;

function type(text: string, composing = false): void {
  const input = field('q');
  input.value = text;
  input.dispatchEvent(new InputEvent('input', { bubbles: true, isComposing: composing }));
}

// Lets the fake clock run and the promises of the request settle.
async function settle(ms = 0): Promise<void> {
  await vi.advanceTimersByTimeAsync(ms);
  for (let i = 0; i < 10; i++) {
    await Promise.resolve();   // the fake clock also holds back setTimeout, so the promises are flushed by hand
  }
}

beforeEach(setup);
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); history.replaceState(null, '', '/'); });

describe('the filters of the list screens', () => {
  it('ask for the new list at once when the day, the status or the category changes, and swap it in without a reload', async () => {
    field('status').value = 'new';
    field('status').dispatchEvent(new Event('change', { bubbles: true }));
    await settle();

    expect(requests).toHaveLength(1);
    expect(requests[0]).toContain('status=new');
    expect(rows()).toBe(1);
    expect(document.querySelector('[data-live="count"]')!.textContent).toBe('Mọi ngày giao: 1 đơn');
    expect(plain).toBe(0);

    field('date').dispatchEvent(new Event('change', { bubbles: true }));
    field('category').dispatchEvent(new Event('change', { bubbles: true }));
    await settle();
    expect(requests).toHaveLength(3);
  });

  it('put the address in step with what is shown, so reload and Back keep the search', async () => {
    type('tran');
    await settle(450);
    expect(location.search).toContain('q=tran');
  });

  it('send the search a moment after the last letter, once', async () => {
    type('t');
    await settle(300);
    type('tr');
    await settle(300);
    expect(requests).toHaveLength(0);   // the second letter started the wait again
    type('trần');
    await settle(449);
    expect(requests).toHaveLength(0);
    await settle(2);
    expect(requests).toHaveLength(1);
    expect(requests[0]).toContain('q=tr%E1%BA%A7n');
    await settle(5000);
    expect(requests).toHaveLength(1);
  });

  it('wait while an input method is building a letter and send after it is done', async () => {
    type('e', true);
    await settle(2000);
    expect(requests).toHaveLength(0);
    field('q').dispatchEvent(new CompositionEvent('compositionend', { bubbles: true }));
    await settle(449);
    expect(requests).toHaveLength(0);
    await settle(2);
    expect(requests).toHaveLength(1);
  });

  it('answer Enter in place and never leave the page', async () => {
    const form = document.querySelector<HTMLFormElement>('form')!;
    const submit = new Event('submit', { bubbles: true, cancelable: true });
    form.dispatchEvent(submit);
    await settle();

    expect(submit.defaultPrevented).toBe(true);
    expect(requests).toHaveLength(1);
    expect(plain).toBe(0);
  });

  it('let only the newest answer change the page', async () => {
    const slow: Array<(r: Response) => void> = [];
    respond = () => new Promise<Response>((resolve) => { slow.push(resolve); });
    type('a');
    await settle(450);
    type('ab');
    await settle(450);
    expect(slow).toHaveLength(2);

    // the answer to the second comes first, then the (out of date) first one
    slow[1]!({ ok: true, redirected: false, text: () => Promise.resolve(answer) } as Response);
    await settle();
    slow[0]!({ ok: true, redirected: false, text: () => Promise.resolve(page('old', '<ul><li>x</li><li>y</li></ul>')) } as Response);
    await settle();

    expect(rows()).toBe(1);
    expect(document.querySelector('[data-live="count"]')!.textContent).toBe('Mọi ngày giao: 1 đơn');
  });

  it('send the form the plain way when the request fails', async () => {
    respond = () => Promise.reject(new Error('offline'));
    field('status').dispatchEvent(new Event('change', { bubbles: true }));
    await settle();

    expect(plain).toBe(1);
    expect(rows()).toBe(3);   // the list was left as it was
  });

  it('send the form the plain way when the answer is a page it cannot swap', async () => {
    respond = () => ok('<p>another page</p>');
    field('status').dispatchEvent(new Event('change', { bubbles: true }));
    await settle();

    expect(plain).toBe(1);
  });

  it('say the new count for a screen reader', async () => {
    field('status').dispatchEvent(new Event('change', { bubbles: true }));
    await settle();

    expect(document.querySelector('[role="status"]')!.textContent).toBe('Mọi ngày giao: 1 đơn');
  });

  it('put the cursor back at the end of a search that came with the page, so typing goes on', async () => {
    history.replaceState(null, '', '/admin/orders?date=&q=tran');
    await load('admin-filters', first.replace('name="q" type="search" value=""', 'name="q" type="search" value="tran"'));
    const search = field('q');

    expect(document.activeElement).toBe(search);
    expect(search.selectionStart).toBe(4);
  });

  it('do nothing on a page without the form', async () => {
    await load('admin-filters', '<p>no form</p>');
    expect(document.body.textContent).toBe('no form');
  });
});
