import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { load } from './support.js';

// What an admin screen says after an action comes as a hidden element and is shown as a toast, so the page does not move.
let open = false;

beforeEach(() => {
  vi.useFakeTimers();
  open = false;
  HTMLElement.prototype.showPopover = function showPopover() { open = true; };
  HTMLElement.prototype.hidePopover = function hidePopover() { open = false; };
});
afterEach(() => vi.useRealTimers());

const toast = (): HTMLElement => document.getElementById('toast')!;
const shell = '<p id="toast" popover="manual" aria-hidden="true"></p><p id="toast-status" role="status"></p>';

describe('the admin toast', () => {
  it('shows the words of a success, takes the hidden element away, and goes after a few seconds', async () => {
    await load('admin-toast', `${shell}<div hidden data-toast="success">Đã lưu món hàng.</div>`);

    expect(toast().textContent).toBe('Đã lưu món hàng.');
    expect(toast().classList.contains('toast--error')).toBe(false);
    expect(open).toBe(true);
    expect(document.querySelector('[data-toast]')).toBeNull();
    vi.advanceTimersByTime(3600);
    expect(open).toBe(false);
  });

  it('shows an error in the red card and keeps it longer, and an error wins over a success', async () => {
    await load('admin-toast', `${shell}<div hidden data-toast="success">Đã lưu.</div><div hidden data-toast="error">Tồn kho đã đổi.</div>`);

    expect(toast().textContent).toBe('Tồn kho đã đổi.');
    expect(toast().classList.contains('toast--error')).toBe(true);
    vi.advanceTimersByTime(7000);
    expect(open).toBe(true);
    vi.advanceTimersByTime(1100);
    expect(open).toBe(false);
  });

  it('is taken away by a press on it', async () => {
    await load('admin-toast', `${shell}<div hidden data-toast="success">Đã lưu.</div>`);
    toast().click();
    expect(open).toBe(false);
  });

  it('does nothing on a page with nothing to say', async () => {
    await load('admin-toast', shell);
    expect(open).toBe(false);
  });
});
