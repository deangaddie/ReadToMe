import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import { withBrokenStorage } from '../../../testing/broken-storage';
import { ScriptLabels } from './script-labels';

beforeEach(() => localStorage.clear());
afterEach(() => localStorage.clear());

describe('ScriptLabels', () => {
  it('starts on in every book', () => {
    expect(new ScriptLabels().shown('earnest')).toBe(true);
  });

  it('keeps each book its own setting for the next page load', () => {
    const labels = new ScriptLabels();
    labels.toggle('earnest');
    expect([labels.shown('earnest'), labels.shown('pygmalion')]).toEqual([false, true]);
    const next = new ScriptLabels();
    expect([next.shown('earnest'), next.shown('pygmalion')]).toEqual([false, true]);
    next.toggle('earnest');
    expect(new ScriptLabels().shown('earnest')).toBe(true);
  });

  it('starts on when storage cannot be read, and still turns off', () => {
    localStorage.setItem('r2m.script-labels.earnest', '0');
    withBrokenStorage('read', () => {
      const labels = new ScriptLabels();
      expect(labels.shown('earnest')).toBe(true);
      labels.toggle('earnest');
      expect(labels.shown('earnest')).toBe(false);
    });
  });

  it('keeps a change in memory when storage cannot be written', () => {
    withBrokenStorage('write', () => {
      const labels = new ScriptLabels();
      labels.toggle('earnest');
      expect(labels.shown('earnest')).toBe(false);
    });
  });
});
