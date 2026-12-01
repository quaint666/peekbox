// Dates in the admin and in the builder are shown and typed as dd/mm/yyyy, the Vietnamese way, whatever language the browser is in (a native
// <input type="date"> follows the browser's own language, so an English browser shows mm/dd/yyyy). Every date box of those pages
// gets a text box in front of it; the real date box stays behind, hidden, and keeps the yyyy-mm-dd value the server reads, so
// the server and the addresses do not change. The calendar button opens the browser's own calendar. Without this file the page
// still works with the plain date box.

const DAY_MONTH_YEAR = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/;

// "25/12/2026" → "2026-12-25"; null when it is not a real day (31/02 is not).
export function toIso(text: string): string | null {
  const match = DAY_MONTH_YEAR.exec(text.trim());
  if (!match) {
    return null;
  }

  const [day, month, year] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const date = new Date(Date.UTC(year, month - 1, day));
  if (year < 1000 || date.getUTCFullYear() !== year || date.getUTCMonth() !== month - 1 || date.getUTCDate() !== day) {
    return null;
  }

  return `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
}

// "2026-12-25" → "25/12/2026"; anything else is shown as it came (a wrong value sent back with an error message).
export function toVietnamese(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return match ? `${match[3]}/${match[2]}/${match[1]}` : iso;
}

const SVG = 'http://www.w3.org/2000/svg';

// The calendar icon, drawn with attributes only (no HTML written from a string).
function calendarIcon(): SVGElement {
  const svg = document.createElementNS(SVG, 'svg');
  for (const [name, value] of Object.entries({ viewBox: '0 0 24 24', width: '20', height: '20', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true', focusable: 'false' })) {
    svg.setAttribute(name, value);
  }

  const box = document.createElementNS(SVG, 'rect');
  for (const [name, value] of Object.entries({ x: '3', y: '5', width: '18', height: '16', rx: '2' })) {
    box.setAttribute(name, value);
  }

  const lines = document.createElementNS(SVG, 'path');
  lines.setAttribute('d', 'M3 10h18M8 3v4M16 3v4');
  svg.append(box, lines);
  return svg;
}

function enhance(native: HTMLInputElement): void {
  if (native.dataset.vi === 'on' || native.type !== 'date') {
    return;
  }

  native.dataset.vi = 'on';
  const wrapper = document.createElement('span');
  wrapper.className = 'date-vi';

  const text = document.createElement('input');
  text.type = 'text';
  text.className = native.className;
  text.id = native.id;   // the label points at the box that is typed in
  text.inputMode = 'numeric';
  text.autocomplete = 'off';
  text.placeholder = 'dd/mm/yyyy';
  text.maxLength = 10;
  text.required = native.required;
  text.readOnly = native.readOnly;
  text.value = toVietnamese(native.value);
  for (const name of ['aria-describedby', 'aria-invalid']) {
    const value = native.getAttribute(name);
    if (value !== null) {
      text.setAttribute(name, value);
    }
  }

  native.removeAttribute('id');
  native.required = false;   // a hidden box cannot show a message: the one in front does
  native.tabIndex = -1;
  native.setAttribute('aria-hidden', 'true');
  native.classList.add('date-vi__native');

  const pick = document.createElement('button');
  pick.type = 'button';
  pick.className = 'date-vi__pick';
  pick.setAttribute('aria-label', 'Chọn ngày từ lịch');
  pick.append(calendarIcon());
  pick.disabled = native.readOnly;

  native.before(wrapper);
  wrapper.append(text, native, pick);
  if (native.autofocus && document.activeElement === document.body) {
    text.focus();
  }

  // The typed text decides the value behind it. Digits alone get their slashes (2512 → 25/12), so a date is typed without
  // reaching for the key.
  const sync = (final: boolean): void => {
    const typed = text.value.trim();
    const iso = typed === '' ? '' : toIso(typed);
    const before = native.value;
    native.value = iso ?? '';
    const bad = typed !== '' && iso === null;
    text.setCustomValidity(bad ? 'Nhập ngày đúng dạng dd/mm/yyyy, ví dụ 25/12/2026.' : '');
    if (final && bad) {
      text.setAttribute('aria-invalid', 'true');
    }

    if (native.value !== before && (iso !== null || final)) {
      native.dispatchEvent(new Event('change', { bubbles: true }));
    }
  };

  text.addEventListener('input', (event) => {
    const inserting = (event as InputEvent).inputType?.startsWith('insert') ?? false;
    const value = text.value;
    // Slashes go where they belong while digits are typed (2512 → 25/12, then 25/122026 → 25/12/2026). A day or a month typed
    // with a slash of its own (5/1/2027) is left alone.
    const tidy = /^[\d/]*$/.test(value) && Array.from(value).every((c, i) => c !== '/' || i === 2 || i === 5);
    if (inserting && tidy) {
      const digits = value.replace(/\D/g, '').slice(0, 8);
      text.value = digits.slice(0, 2) + (digits.length > 2 ? `/${digits.slice(2, 4)}` : '') + (digits.length > 4 ? `/${digits.slice(4)}` : '');
    }

    text.removeAttribute('aria-invalid');
    sync(false);
  });
  text.addEventListener('blur', () => sync(true));

  // A day chosen in the calendar.
  native.addEventListener('change', () => {
    if (document.activeElement !== text) {
      text.value = toVietnamese(native.value);
      text.setCustomValidity('');
      text.removeAttribute('aria-invalid');
    }
  });
  pick.addEventListener('click', () => {
    try {
      native.showPicker();
    } catch {
      native.focus();   // a browser without showPicker: the plain box is at least focused
    }
  });
}

export function enhanceAll(root: ParentNode = document): void {
  root.querySelectorAll<HTMLInputElement>('input[type="date"]').forEach(enhance);
}

enhanceAll();
