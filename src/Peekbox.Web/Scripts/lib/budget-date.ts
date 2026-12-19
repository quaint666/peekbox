// The rules step 1 of the builder checks while the visitor types: the budget and the date, written as plain functions
// so ScriptTests can run them. The server checks both again (BuilderLimits); these only say it sooner.
// Dates are yyyy-mm-dd strings throughout, as the server's day chips send them.

// 500000 -> "500.000đ", as Formatting/Vnd.cs writes it. A bigint keeps every digit of a budget past 2^53.
export function vnd(amount: number | bigint): string {
  const whole = typeof amount === 'bigint' ? amount : BigInt(Math.round(amount));
  return String(whole).replace(/\B(?=(\d{3})+(?!\d))/g, '.') + 'đ';
}

// The server's rule, BuilderLimits.ParseBudget, word for word (decision 2026-12-19: 0đ is a budget, as on the live site):
// plain digits, or digits in groups of three split by dots or spaces, with an optional "đ" at the end. A dot anywhere else
// is a typo: "1.5" and "500.00" are not a budget, never 15đ or 50.000đ. Up to what a C# long holds. Null when it is not one.
const grouped = /^[0-9]{1,3}([. \u00A0][0-9]{3})+$/;
const longMax = 9223372036854775807n;
export function readBudget(text: string): bigint | null {
  let cleaned = text.trim();
  if (cleaned.endsWith('đ') || cleaned.endsWith('Đ')) cleaned = cleaned.slice(0, -1).trimEnd();
  if (!/^[0-9]+$/.test(cleaned) && !grouped.test(cleaned)) return null;
  const amount = BigInt(cleaned.replace(/[^0-9]/g, ''));
  return amount <= longMax ? amount : null;
}

const pad = (n: number): string => String(n).padStart(2, '0');

export function iso(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

// Noon, so a change of clock never moves the day.
export function day(text: string): Date {
  return new Date(`${text}T12:00`);
}

// "2026-12-21" -> "21/12/2026"
export function dmy(text: string): string {
  return text.split('-').reverse().join('/');
}

export type DateRead = { date: string } | { problem: 'invalid' | 'early' | 'late' };

// A typed day/month/year, checked against the first and the last day that can be delivered.
export function readDate(text: string, first: string, last: string): DateRead {
  const m = text.trim().match(/^(\d{1,2})\/(\d{1,2})\/(\d{4})$/);
  if (!m) return { problem: 'invalid' };
  const date = `${m[3]}-${pad(Number(m[2]))}-${pad(Number(m[1]))}`;
  const parsed = day(date);
  if (Number.isNaN(parsed.getTime()) || iso(parsed) !== date) return { problem: 'invalid' };
  if (date < first) return { problem: 'early' };
  if (date > last) return { problem: 'late' };
  return { date };
}

// While typing at the end of the box, the slashes come by themselves: "21" -> "21/", "2112" -> "21/12/".
export function autoSlash(value: string): string {
  const v = value.replace(/\/{2,}/g, '/');
  if (/^\d{2}$|^\d{1,2}\/\d{2}$/.test(v)) return v + '/';
  if (/^\d{3,}$/.test(v)) return v.slice(0, 2) + '/' + (v.length >= 4 ? v.slice(2, 4) + '/' + v.slice(4) : v.slice(2));
  return v;
}

// Whether a wrong date is worth a message yet: a whole date, or a letter that can never be one.
export function complainNow(value: string): boolean {
  return /^\d+\/\d+\/\d{4}$|[^\d/]/.test(value);
}

// "Thứ Hai 21/12"; a day of another year than today keeps its year. names starts on Sunday.
export function dayName(date: string, today: string, names: readonly string[]): string {
  const shown = date.slice(0, 4) === today.slice(0, 4) ? dmy(date).slice(0, 5) : dmy(date);
  return `${names[day(date).getDay()] ?? ''} ${shown}`;
}

// The cells of one month, Monday first: null for the empty cells before the 1st, then each day as yyyy-mm-dd.
export function monthCells(month: string): (string | null)[] {
  const [y, m] = month.split('-').map(Number) as [number, number];
  const count = new Date(y, m, 0).getDate();
  const blanks = (new Date(y, m - 1, 1).getDay() + 6) % 7;
  return [...Array<null>(blanks).fill(null), ...Array.from({ length: count }, (_, k) => `${month}-${pad(k + 1)}`)];
}

// The month before or after (yyyy-mm).
export function addMonths(month: string, step: number): string {
  const [y, m] = month.split('-').map(Number) as [number, number];
  return iso(new Date(y, m - 1 + step, 1, 12)).slice(0, 7);
}
