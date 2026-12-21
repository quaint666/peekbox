import { describe, expect, it } from 'vitest';
import { updateEdges } from '../Scripts/lib/edges.js';

function list(scrollWidth: number, clientWidth: number, scrollLeft: number): HTMLElement {
  document.body.innerHTML = '<div id="row" data-edges></div>';
  const row = document.querySelector<HTMLElement>('#row')!;
  Object.defineProperty(row, 'scrollWidth', { configurable: true, value: scrollWidth });
  Object.defineProperty(row, 'clientWidth', { configurable: true, value: clientWidth });
  row.scrollLeft = scrollLeft;
  updateEdges();
  return row;
}

describe('edges', () => {
  it('a sideways list at its start fades only at the end', () => {
    const row = list(600, 300, 0);
    expect(row.classList.contains('has-more-end')).toBe(true);
    expect(row.classList.contains('has-more-start')).toBe(false);
  });

  it('in the middle it fades at both ends, and at the end only at the start', () => {
    expect([...list(600, 300, 100).classList].sort()).toEqual(['has-more-end', 'has-more-start']);
    const end = list(600, 300, 300);
    expect(end.classList.contains('has-more-start')).toBe(true);
    expect(end.classList.contains('has-more-end')).toBe(false);
  });

  it('a list that fits has no fade', () => {
    expect(list(300, 300, 0).className).toBe('');
  });
});
