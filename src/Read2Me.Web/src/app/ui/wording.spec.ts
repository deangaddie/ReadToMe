import { describe, expect, it } from 'bun:test';
import { counted, plural } from './wording';

describe('counted', () => {
  it.each([
    [0, '0 lines'],
    [1, '1 line'],
    [2, '2 lines'],
  ])('%i is "%s"', (n, words) => {
    expect(counted(n, 'line')).toBe(words);
  });

  it('takes a plural of its own', () => {
    expect([1, 2].map((n) => counted(n, 'entry', 'entries'))).toEqual(['1 entry', '2 entries']);
  });
});

describe('plural', () => {
  it.each([
    [0, 's'],
    [1, ''],
    [2, 's'],
    [60, 's'],
  ])('%i takes "%s"', (n, suffix) => {
    expect(plural(n)).toBe(suffix);
  });
});
