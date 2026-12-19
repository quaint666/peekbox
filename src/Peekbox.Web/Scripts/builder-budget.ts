// Step 1 of the builder (/builder, 2026-12-19 mockup): the quick amounts and the day chips, the budget's format, the
// slashes in the date while it is typed, the red messages at once and the calendar.
// The server checks the budget and the date again when the form is sent. Every word shown is read from the page.

import { addMonths, autoSlash, complainNow, day, dayName, dmy, monthCells, readBudget, readDate, vnd, type DateRead } from './lib/budget-date.js';

const form = document.getElementById('budget-form') as HTMLFormElement | null;
const budget = document.getElementById('budget') as HTMLInputElement | null;
const budgetError = document.getElementById('budget-error');
const dateInput = document.getElementById('delivery-date') as HTMLInputElement | null;
const dateError = document.getElementById('date-error');
const dateBox = document.getElementById('date-box');
const calendar = document.getElementById('calendar');
const opener = document.querySelector<HTMLButtonElement>('[data-calendar]');
const amounts = document.getElementById('amounts');
const days = document.getElementById('days');

const reduced = (): boolean => window.matchMedia('(prefers-reduced-motion: reduce)').matches;

if (form && budget && budgetError && dateInput && dateError && dateBox && calendar && opener && amounts && days) {
  const data = form.dataset;
  const first = data['earliest'] ?? '';
  const last = data['latest'] ?? '';
  const today = data['today'] ?? '';
  const weekdays = (data['weekdays'] ?? '').split(',');
  const dayNames = (data['days'] ?? '').split(',');
  const problems: Record<string, string> = { invalid: data['errorInvalid'] ?? '', early: data['errorEarly'] ?? '', late: data['errorLate'] ?? '' };
  const presets = Array.from(days.querySelectorAll<HTMLButtonElement>('[data-day]:not([data-day="other"])')).map((b) => b.dataset['day'] ?? '');
  const otherChip = days.querySelector<HTMLButtonElement>('[data-day="other"]');

  // The date in use: the one the page came with (when it could be read), then each one picked. Leaving the box
  // without a new date brings it back.
  const start = readDate(dateInput.value, first, last);
  let chosen: string | null = 'date' in start ? start.date : null;
  let other = false;   // the date box is being used: "Ngày khác" is marked
  let view = (chosen ?? first).slice(0, 7);

  // ---- The budget ----
  const markAmount = (): void => {
    const shown = readBudget(budget.value);
    amounts.querySelectorAll<HTMLButtonElement>('[data-amount]').forEach((b) => b.setAttribute('aria-pressed', String(shown !== null && BigInt(b.dataset['amount'] ?? '-1') === shown && budgetError.textContent === '')));
  };
  const setBudgetError = (text: string): void => {
    budgetError.textContent = text;
    if (text) budget.setAttribute('aria-invalid', 'true');
    else budget.removeAttribute('aria-invalid');
    markAmount();
  };
  const readBud = (): boolean => {
    const amount = readBudget(budget.value);
    if (amount === null) {
      setBudgetError(data['errorBudget'] ?? '');
      return false;
    }
    budget.value = vnd(amount);
    setBudgetError('');
    return true;
  };
  budget.addEventListener('blur', () => {
    if (budget.value.trim() !== '' || budgetError.textContent !== '') readBud();
  });
  amounts.addEventListener('click', (event) => {
    const chip = event.target instanceof Element ? event.target.closest<HTMLButtonElement>('[data-amount]') : null;
    if (!chip) return;
    budget.value = vnd(BigInt(chip.dataset['amount'] ?? '0'));
    setBudgetError('');
  });

  // ---- The date ----
  const markDays = (): void => {
    const wrong = dateError.textContent !== '';
    days.querySelectorAll<HTMLButtonElement>('[data-day]').forEach((b) => {
      const id = b.dataset['day'];
      const on = id === 'other' ? other || wrong || (chosen !== null && !presets.includes(chosen)) : !other && !wrong && id === chosen;
      b.setAttribute('aria-pressed', String(on));
    });
  };
  const setDateError = (text: string): void => {
    dateError.textContent = text;
    if (text) dateInput.setAttribute('aria-invalid', 'true');
    else dateInput.removeAttribute('aria-invalid');
    place();
  };

  // The calendar floats right under the box; only where it would cover the red message (a phone) it opens under that
  // message. The page then scrolls just enough to show all of it.
  let placing = 0;
  const place = (): void => {
    window.clearTimeout(placing);
    placing = window.setTimeout(() => {
      if (calendar.hidden) return;
      const box = dateBox.getBoundingClientRect();
      const range = document.createRange();
      range.selectNodeContents(dateError);
      const hit = dateError.textContent !== '' && range.getBoundingClientRect().right + 8 > calendar.getBoundingClientRect().left;
      calendar.style.top = `${(hit ? dateError.getBoundingClientRect().bottom - box.top : box.height) + 8}px`;
      const r = calendar.getBoundingClientRect();
      const header = document.querySelector<HTMLElement>('.site-header')?.offsetHeight ?? 0;
      const y = Math.min(r.bottom + 16 - window.innerHeight, r.top - header - 8);
      if (y > 0) window.scrollBy({ top: y, behavior: reduced() ? 'auto' : 'smooth' });
    }, 150);
  };

  const drawCalendar = (): void => {
    const [y, m] = view.split('-').map(Number) as [number, number];
    const head = document.createElement('div');
    head.className = 'calendar__head';
    const arrow = (step: number, label: string, text: string, off: boolean): HTMLButtonElement => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'icon-btn';
      b.dataset['month'] = String(step);
      b.setAttribute('aria-label', label);
      b.textContent = text;
      b.disabled = off;
      return b;
    };
    head.append(
      arrow(-1, calendar.dataset['previous'] ?? '', '‹', view <= first.slice(0, 7)),
      (data['month'] ?? '').replace('{0}', String(m)).replace('{1}', String(y)),
      arrow(1, calendar.dataset['next'] ?? '', '›', view >= last.slice(0, 7)),
    );
    const grid = document.createElement('div');
    grid.className = 'calendar__grid';
    for (const name of weekdays) {
      const s = document.createElement('span');
      s.textContent = name;
      grid.append(s);
    }
    for (const cell of monthCells(view)) {
      if (cell === null) {
        grid.append(document.createElement('span'));
        continue;
      }
      const b = document.createElement('button');
      b.type = 'button';
      b.dataset['pick'] = cell;
      b.textContent = String(day(cell).getDate());
      b.setAttribute('aria-label', dayName(cell, today, dayNames));
      b.setAttribute('aria-pressed', String(cell === chosen));
      b.disabled = cell < first || cell > last;
      grid.append(b);
    }
    calendar.replaceChildren(head, grid);
    place();
  };

  // Opening the date box marks "Ngày khác" at once.
  const openDate = (): void => {
    if (other) return;
    other = true;
    view = (chosen ?? first).slice(0, 7);
    drawCalendar();
    calendar.hidden = false;
    opener.setAttribute('aria-expanded', 'true');
    markDays();
    place();
  };
  // Leaving it without a new date brings the day before back; a wrong date stays, with its message.
  const closeDate = (): void => {
    if (!other) return;
    other = false;
    calendar.hidden = true;
    opener.setAttribute('aria-expanded', 'false');
    const text = dateInput.value.trim();
    const read: DateRead = text ? readDate(text, first, last) : chosen ? { date: chosen } : { problem: 'invalid' };
    if ('date' in read) {
      chosen = read.date;
      dateInput.value = dmy(read.date);
      setDateError('');
    } else if (text) {
      setDateError(problems[read.problem] ?? '');
    }
    markDays();
  };
  const pickDate = (date: string): void => {
    dateInput.value = dmy(date);
    other = true;
    closeDate();
  };
  const focusPressedDay = (): void => days.querySelector<HTMLButtonElement>('[aria-pressed="true"]')?.focus({ preventScroll: true });

  const inDateArea = (target: EventTarget | null): boolean => target instanceof Element && (dateBox.contains(target) || target === otherChip);

  dateInput.addEventListener('focus', () => {
    openDate();
    dateInput.select();
  });
  document.addEventListener('focusin', (event) => {
    if (other && !inDateArea(event.target)) closeDate();
  });
  document.addEventListener('pointerdown', (event) => {
    if (other && !inDateArea(event.target)) closeDate();
  });
  opener.addEventListener('click', () => {
    if (other && !calendar.hidden && document.activeElement !== dateInput) closeDate();
    else openDate();
  });
  days.addEventListener('click', (event) => {
    const chip = event.target instanceof Element ? event.target.closest<HTMLButtonElement>('[data-day]') : null;
    if (!chip || chip.disabled) return;
    if (chip.dataset['day'] === 'other') dateInput.focus();
    else pickDate(chip.dataset['day'] ?? '');
  });
  calendar.addEventListener('click', (event) => {
    const target = event.target instanceof Element ? event.target.closest<HTMLButtonElement>('button') : null;
    if (!target || target.disabled) return;
    if (target.dataset['month']) {
      const step = Number(target.dataset['month']);
      view = addMonths(view, step);
      drawCalendar();
      (calendar.querySelector<HTMLButtonElement>(`[data-month="${step}"]:not(:disabled)`) ?? calendar.querySelector<HTMLButtonElement>('[data-month]:not(:disabled)'))?.focus();
    } else if (target.dataset['pick']) {
      pickDate(target.dataset['pick']);
      focusPressedDay();
    }
  });
  document.addEventListener('keydown', (event) => {
    if (event.key !== 'Escape' || !other) return;
    dateInput.value = chosen ? dmy(chosen) : '';
    closeDate();
    focusPressedDay();
  });
  dateInput.addEventListener('input', (event) => {
    const typing = !(event as InputEvent).inputType?.startsWith('delete') && dateInput.selectionStart === dateInput.value.length;
    if (typing) {
      const fixed = autoSlash(dateInput.value);
      if (fixed !== dateInput.value) dateInput.value = fixed;
    }
    const read = readDate(dateInput.value, first, last);
    if ('date' in read) {
      view = read.date.slice(0, 7);
      setDateError('');
      drawCalendar();
    } else {
      setDateError(complainNow(dateInput.value) ? problems[read.problem] ?? '' : '');
    }
  });

  // ---- Sending ----
  form.addEventListener('submit', (event) => {
    if (other) closeDate();
    if (!readBud()) {
      event.preventDefault();
      budget.focus();
      return;
    }
    if (chosen === null && dateError.textContent === '') setDateError(problems['invalid'] ?? '');
    if (dateError.textContent !== '') {
      event.preventDefault();
      dateInput.focus();
    }
  });

  markAmount();
}
