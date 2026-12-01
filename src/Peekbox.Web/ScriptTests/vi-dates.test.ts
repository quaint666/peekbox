import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { load } from './support.js';

// Dates in the admin are shown and typed as dd/mm/yyyy; the real date box stays behind and keeps yyyy-mm-dd for the server.
const html = `
  <form>
    <label for="day">Ngày giao</label>
    <input class="input" id="day" name="date" type="date" value="2026-12-25" required aria-describedby="hint">
    <input class="input" id="other" name="other" type="date" readonly value="2027-01-02">
  </form>`;

let changes = 0;

const text = (): HTMLInputElement => document.querySelector<HTMLInputElement>('input[type="text"]#day')!;
const native = (): HTMLInputElement => document.querySelector<HTMLInputElement>('input[name="date"]')!;

// What typing does: one character at a time, each raising an input event.
function typeKeys(keys: string): void {
  text().focus();   // typing happens in the focused box
  for (const key of keys) {
    text().value += key;
    text().dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: key }));
  }
}

function clear(): void {
  text().value = '';
  text().dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'deleteContentBackward' }));
}

beforeEach(async () => {
  changes = 0;
  await load('vi-dates', html);
  native().addEventListener('change', () => { changes += 1; });
});
afterEach(() => { document.body.innerHTML = ''; });

describe('the conversion', () => {
  it('turns dd/mm/yyyy into the ISO day and back, and refuses a day that does not exist', async () => {
    const { toIso, toVietnamese } = await import('../Scripts/vi-dates.js');

    expect(toIso('25/12/2026')).toBe('2026-12-25');
    expect(toIso(' 5/1/2027 ')).toBe('2027-01-05');
    expect(toIso('29/02/2028')).toBe('2028-02-29');
    expect(toIso('29/02/2027')).toBeNull();
    expect(toIso('31/04/2026')).toBeNull();
    expect(toIso('12/25/2026')).toBeNull();   // month 25
    expect(toIso('2026-12-25')).toBeNull();
    expect(toIso('25/12/26')).toBeNull();
    expect(toVietnamese('2026-12-25')).toBe('25/12/2026');
    expect(toVietnamese('not a date')).toBe('not a date');
  });
});

describe('a date box of the admin', () => {
  it('shows the day as dd/mm/yyyy in a text box that takes over the label, and keeps the real value behind', () => {
    expect(text().value).toBe('25/12/2026');
    expect(text().placeholder).toBe('dd/mm/yyyy');
    expect(text().required).toBe(true);
    expect(text().getAttribute('aria-describedby')).toBe('hint');
    expect(text().name).toBe('');   // only the box behind is sent
    expect(native().value).toBe('2026-12-25');
    expect(native().required).toBe(false);   // a hidden box cannot show a message
    expect(native().id).toBe('');
    expect(document.querySelector('label')!.getAttribute('for')).toBe('day');
  });

  it('put the slashes in while digits are typed and send the day behind once it is whole', () => {
    clear();
    changes = 0;
    typeKeys('2512');
    expect(text().value).toBe('25/12');
    expect(native().value).toBe('');
    typeKeys('2027');
    expect(text().value).toBe('25/12/2027');
    expect(native().value).toBe('2027-12-25');
    expect(changes).toBe(1);   // announced once, when it became a day
  });

  it('leave a day or month typed with its own slash alone', () => {
    clear();
    typeKeys('5/1/2027');
    expect(text().value).toBe('5/1/2027');
    expect(native().value).toBe('2027-01-05');
  });

  it('refuse a day that does not exist with a message, and send nothing', () => {
    clear();
    typeKeys('31/02/2026');
    text().dispatchEvent(new Event('blur'));

    expect(native().value).toBe('');
    expect(text().validationMessage).toContain('dd/mm/yyyy');
    expect(text().getAttribute('aria-invalid')).toBe('true');
    expect(text().form!.checkValidity()).toBe(false);
  });

  it('send an emptied box as no day', () => {
    changes = 0;
    clear();
    expect(native().value).toBe('');
    expect(changes).toBe(1);
    expect(text().validity.customError).toBe(false);   // empty is not a wrong day; a required box says so by itself (valueMissing)
    expect(text().validity.valueMissing).toBe(true);
  });

  it('follow a day chosen in the calendar', () => {
    native().value = '2027-03-09';
    native().dispatchEvent(new Event('change', { bubbles: true }));

    expect(text().value).toBe('09/03/2027');
  });

  it('keep a read-only day read-only, with its calendar button off', () => {
    const other = document.querySelector<HTMLInputElement>('input[type="text"][readonly]')!;
    expect(other.value).toBe('02/01/2027');
    const buttons = document.querySelectorAll<HTMLButtonElement>('.date-vi__pick');
    expect(buttons[0]!.disabled).toBe(false);
    expect(buttons[1]!.disabled).toBe(true);
  });

  it('do the work once for a box, even when asked twice', async () => {
    const { enhanceAll } = await import('../Scripts/vi-dates.js');
    enhanceAll();
    expect(document.querySelectorAll('.date-vi')).toHaveLength(2);
  });
});
