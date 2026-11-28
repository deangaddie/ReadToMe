import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { THEME_CACHE_KEY, THEME_STYLE_ID, clearThemeCache, writeThemeCache } from './theme-cache';

/** The classic inline script in index.html that paints the cached theme before the host answers. */
function bootScript(): string {
  const html = readFileSync(join(import.meta.dir, '../../../index.html'), 'utf8');
  const scripts = [...html.matchAll(/<script nonce="__CSP_NONCE__">([\s\S]*?)<\/script>/g)];
  expect(scripts).toHaveLength(1);
  return scripts[0]![1]!;
}

function runBootScript(): void {
  // eslint-disable-next-line no-implied-eval -- runs the page's own inline script, as the browser does
  new Function(bootScript())();
}

/** Makes reading `localStorage` throw, as Chromium does with site data blocked; returns the undo. */
function blockStorage(): () => void {
  const own = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
  Object.defineProperty(globalThis, 'localStorage', {
    configurable: true,
    get() {
      throw new DOMException('blocked', 'SecurityError');
    },
  });
  return () => {
    if (own) Object.defineProperty(globalThis, 'localStorage', own);
    else delete (globalThis as { localStorage?: Storage }).localStorage;
  };
}

function reset(): void {
  localStorage.clear();
  document.getElementById(THEME_STYLE_ID)?.remove();
  delete document.documentElement.dataset['theme'];
}

describe('theme cache', () => {
  beforeEach(reset);
  afterEach(reset);

  it('writes the scheme and the stylesheet under one key', () => {
    writeThemeCache({ isDark: true, css: ':root { --r2m-surface: #101010; }' });

    expect(JSON.parse(localStorage.getItem(THEME_CACHE_KEY)!)).toEqual({
      isDark: true,
      css: ':root { --r2m-surface: #101010; }',
    });
  });

  it('clear removes the entry', () => {
    writeThemeCache({ isDark: false, css: 'x' });
    clearThemeCache();
    expect(localStorage.getItem(THEME_CACHE_KEY)).toBeNull();
  });

  it('swallows storage that throws', () => {
    const unblock = blockStorage();
    try {
      expect(() => localStorage.setItem('probe', 'x')).toThrow();
      expect(() => writeThemeCache({ isDark: true, css: 'x' })).not.toThrow();
      expect(() => clearThemeCache()).not.toThrow();
    } finally {
      unblock();
    }
  });

  it('the index.html boot script paints what the cache holds', () => {
    writeThemeCache({ isDark: true, css: ':root { --r2m-surface: #101010; }' });

    runBootScript();

    expect(document.documentElement.dataset['theme']).toBe('dark');
    const style = document.getElementById(THEME_STYLE_ID);
    expect(style?.tagName).toBe('STYLE');
    expect(style?.textContent).toBe(':root { --r2m-surface: #101010; }');
  });

  it('the boot script does nothing with no cache, a corrupt one, or storage that throws', () => {
    runBootScript();
    localStorage.setItem(THEME_CACHE_KEY, '{not json');
    runBootScript();
    const unblock = blockStorage();
    try {
      expect(() => localStorage.getItem('probe')).toThrow();
      runBootScript();
    } finally {
      unblock();
    }

    expect(document.documentElement.dataset['theme']).toBeUndefined();
    expect(document.getElementById(THEME_STYLE_ID)).toBeNull();
  });

  it('index.html declares both schemes before anything renders', () => {
    const html = readFileSync(join(import.meta.dir, '../../../index.html'), 'utf8');
    expect(html).toContain('<meta name="color-scheme" content="light dark" />');
    expect(html.indexOf('name="color-scheme"')).toBeLessThan(html.indexOf('<script'));
  });
});
