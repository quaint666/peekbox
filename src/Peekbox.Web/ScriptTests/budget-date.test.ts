import { describe, expect, it } from 'vitest';
import { readBudget, vnd } from '../Scripts/lib/budget-date.js';

// Step 1's budget box follows the server's rule (BuilderLimits.ParseBudget). These are the examples of BuilderLimitsTests,
// so the browser and the server say yes and no to the same text.
describe('readBudget', () => {
  it.each([
    ['500000', 500_000n],
    ['500.000đ', 500_000n],
    ['500.000 đ', 500_000n],
    ['1.000.000Đ', 1_000_000n],
    ['500 000', 500_000n],
    ['  300000  ', 300_000n],
    ['0', 0n],
    ['9223372036854775807', 9223372036854775807n],
    ['9.223.372.036.854.775.807', 9223372036854775807n],
    ['1.000 000đ', 1_000_000n],
    ['500\u00A0000', 500_000n],
  ])('reads %j as %s', (text, expected) => {
    expect(readBudget(text)).toBe(expected);
  });

  it.each([
    '', '   ', 'đ', 'abc', '-5', '500,000', '12abc', '٣٠٠', '1.5', '500.00', '5.00.000', '1.0000', '.500', '500.',
    '500..000', '1.000.00đ', '5 00 000', '9223372036854775808', '99999999999999999999999',
  ])('refuses %j', (text) => {
    expect(readBudget(text)).toBeNull();
  });
});

describe('vnd', () => {
  it('writes the amount with dots and đ, every digit kept', () => {
    expect(vnd(0n)).toBe('0đ');
    expect(vnd(500_000)).toBe('500.000đ');
    expect(vnd(9223372036854775807n)).toBe('9.223.372.036.854.775.807đ');
  });
});
