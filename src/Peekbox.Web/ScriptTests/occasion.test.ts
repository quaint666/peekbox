import { afterEach, describe, expect, it, vi } from 'vitest';
import { load, tick } from './support.js';

const page = (tier: 'all' | '500', hop: 'a' | 'b'): string => `
  <div class="occ-budget"><div class="occ-budget__row" data-edges>
    <a class="occ-budget__link" id="all" href="/dip/tet"${tier === 'all' ? ' aria-current="true"' : ''}>Tất cả</a>
    <a class="occ-budget__link" id="b500" href="/dip/tet?ngan-sach=500000"${tier === '500' ? ' aria-current="true"' : ''}>500.000đ</a></div></div>
  <div id="occ-pick"><ul class="occ-grid">
    <li><a class="occ-card" id="ca" href="/dip/tet?hop=a"${hop === 'a' ? ' aria-current="true"' : ''}>A</a></li>
    <li><a class="occ-card" id="cb" href="/dip/tet?hop=b"${hop === 'b' ? ' aria-current="true"' : ''}>B</a></li></ul>
    <div class="occ-slipbox" id="occ-slip"><h2 class="slip__title">Slip ${tier}-${hop}</h2></div></div>
  <dialog id="occ-dialog"><button type="button" data-close>Đóng</button></dialog>`;

const reply = (body: string): Response => ({ ok: true, status: 200, redirected: false, text: () => Promise.resolve(body) }) as Response;
const slipTitle = (): string => document.querySelector('.slip__title')?.textContent ?? '';
const current = (selector: string): string => [...document.querySelectorAll(`${selector}[aria-current]`)].map((a) => a.id).join(',');

function stubWindow(phone: boolean): void {
  Object.defineProperty(window, 'matchMedia', { configurable: true, writable: true, value: (query: string) => ({ matches: phone && query.includes('860'), addEventListener: () => {}, removeEventListener: () => {} }) });
  const proto = HTMLDialogElement.prototype as unknown as { showModal: () => void; close: () => void };
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute('open', ''); };
  proto.close = function (this: HTMLDialogElement) { this.removeAttribute('open'); this.dispatchEvent(new Event('close')); };
}

async function setup(phone: boolean, answer: string): Promise<ReturnType<typeof vi.spyOn>> {
  stubWindow(phone);
  window.scrollBy = vi.fn() as unknown as typeof window.scrollBy;
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(reply(answer));
  await load('occasion', page('all', 'a'));
  return fetchMock;
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('occasion page', () => {
  it('marks the page as scripted, so the stylesheet hides the slip on a phone', async () => {
    stubWindow(false);
    await load('occasion', `<div class="occ">${page('all', 'a')}</div>`);
    expect(document.querySelector('.occ')!.hasAttribute('data-script')).toBe(true);
  });

  it('a budget link asks for that page, swaps the cards and the slip, moves the mark and keeps the focus', async () => {
    const fetchMock = await setup(false, `<body>${page('500', 'b')}</body>`);
    const link = document.querySelector<HTMLAnchorElement>('#b500')!;
    link.focus();
    link.click();
    await tick();

    expect(String(fetchMock.mock.calls[0]?.[0])).toContain('/dip/tet?ngan-sach=500000');
    expect(slipTitle()).toBe('Slip 500-b');
    expect(current('.occ-budget__link')).toBe('b500');
    expect(current('.occ-card')).toBe('cb');
    expect(document.activeElement).toBe(link);
    expect(window.location.search).toBe('?ngan-sach=500000');
  });

  it('a card link swaps only the slip and the mark on the cards, and the focus stays on the card', async () => {
    await setup(false, `<body>${page('all', 'b')}</body>`);
    const grid = document.querySelector('.occ-grid');
    const card = document.querySelector<HTMLAnchorElement>('#cb')!;
    card.focus();
    card.click();
    await tick();

    expect(slipTitle()).toBe('Slip all-b');
    expect(current('.occ-card')).toBe('cb');
    expect(document.querySelector('.occ-grid')).toBe(grid);
    expect(document.activeElement).toBe(card);
    expect(document.querySelector<HTMLDialogElement>('#occ-dialog')!.hasAttribute('open')).toBe(false);
  });

  it('on a phone a card opens its slip in the dialog, and closing puts the slip back and the focus on the card', async () => {
    await setup(true, `<body>${page('all', 'b')}</body>`);
    const dialog = document.querySelector<HTMLDialogElement>('#occ-dialog')!;
    const card = document.querySelector<HTMLAnchorElement>('#cb')!;
    card.click();
    await tick();

    expect(dialog.hasAttribute('open')).toBe(true);
    expect(dialog.querySelector('.slip__title')?.textContent).toBe('Slip all-b');
    expect(document.querySelectorAll('#occ-slip')).toHaveLength(1);

    dialog.querySelector<HTMLElement>('[data-close]')!.click();
    expect(dialog.hasAttribute('open')).toBe(false);
    expect(document.querySelector('#occ-pick #occ-slip')).not.toBeNull();
    expect(document.activeElement).toBe(card);
  });

  it('a click on the backdrop closes the dialog', async () => {
    await setup(true, `<body>${page('all', 'b')}</body>`);
    const dialog = document.querySelector<HTMLDialogElement>('#occ-dialog')!;
    document.querySelector<HTMLAnchorElement>('#cb')!.click();
    await tick();
    dialog.click();
    expect(dialog.hasAttribute('open')).toBe(false);
  });

  it('a request that fails leaves the page as it was', async () => {
    await setup(false, '');
    vi.spyOn(globalThis, 'fetch').mockRejectedValue(new Error('down'));
    const assign = vi.fn();
    vi.spyOn(window, 'location', 'get').mockReturnValue({ ...window.location, assign } as unknown as Location);
    document.querySelector<HTMLAnchorElement>('#b500')!.click();
    await tick();

    expect(slipTitle()).toBe('Slip all-a');
    expect(current('.occ-budget__link')).toBe('all');
  });

  it('a click with a modifier key is left to the browser', async () => {
    const fetchMock = await setup(false, '');
    const event = new MouseEvent('click', { bubbles: true, cancelable: true, ctrlKey: true });
    document.querySelector('#b500')!.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(false);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
