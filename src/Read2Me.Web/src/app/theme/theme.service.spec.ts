import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import type { AppTheme } from '@app/api';
import { PALETTE_DEFAULTS } from '../../testing/themes';
import { resetServices } from '@app/core/services';
import { FakeApi, problem } from '../../testing/fake-api';
import { THEME_CACHE_KEY, THEME_STYLE_ID } from './theme-cache';
import { buildThemeStylesheet } from './theme-css';
import { ThemeService } from './theme.service';

const light: AppTheme = {
  ...PALETTE_DEFAULTS,
  id: 1,
  name: 'Light',
  isBuiltIn: true,
  isDark: false,
  primary: '#594AE2',
  secondary: '#FF4081',
};
const dark: AppTheme = { ...light, id: 2, name: 'Dark', isDark: true, primary: '#7C5CBF' };
const orange: AppTheme = {
  ...PALETTE_DEFAULTS,
  id: 10,
  name: 'Orange',
  isBuiltIn: false,
  isDark: true,
  primary: '#ff9900',
  secondary: '#00aaff',
};

interface FakeMediaQuery {
  matches: boolean;
  fire(matches: boolean): void;
}

function installMatchMedia(initialDark: boolean): FakeMediaQuery {
  let handler: ((e: { matches: boolean }) => void) | null = null;
  const fake: FakeMediaQuery = {
    matches: initialDark,
    fire(matches) {
      fake.matches = matches;
      handler?.({ matches });
    },
  };
  Object.defineProperty(globalThis, 'matchMedia', {
    configurable: true,
    writable: true,
    value: () => ({
      matches: fake.matches,
      addEventListener: (_: string, h: (e: { matches: boolean }) => void) => (handler = h),
      removeEventListener: () => undefined,
    }),
  });
  return fake;
}

const THEMES = '/api/settings/themes';
const SELECTION = '/api/settings/themes/selection';

describe('ThemeService', () => {
  let api: FakeApi;
  let media: FakeMediaQuery;

  beforeEach(() => {
    resetServices();
    media = installMatchMedia(false);
    document.getElementById('r2m-theme')?.remove();
    delete document.documentElement.dataset['theme'];
    api = new FakeApi();
    api.install();
  });

  afterEach(() => {
    document.getElementById('r2m-theme')?.remove();
    delete document.documentElement.dataset['theme'];
  });

  async function boot(selection: {
    selectedThemeId: number | null;
    followSystemPreference: boolean;
  }) {
    api.on('GET', THEMES, [light, dark, orange]);
    api.on('GET', SELECTION, selection);
    const service = new ThemeService();
    await service.load();
    return service;
  }

  function styleText(): string {
    return document.getElementById('r2m-theme')?.textContent ?? '';
  }

  it('applies the selected theme as data-theme + a stylesheet on boot', async () => {
    const service = await boot({ selectedThemeId: orange.id, followSystemPreference: false });

    expect(service.effective()?.name).toBe('Orange');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(styleText()).toContain('--r2m-accent: #ff9900;');
    expect(service.preference()).toBe('dark');
  });

  it('follows the OS preference live without a reload', async () => {
    const service = await boot({ selectedThemeId: orange.id, followSystemPreference: true });
    expect(service.effective()?.name).toBe('Light');
    expect(document.documentElement.dataset['theme']).toBe('light');
    expect(service.preference()).toBe('system');

    media.fire(true);

    expect(service.effective()?.name).toBe('Dark');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(styleText()).toContain('--r2m-accent: #7c5cbf;');
  });

  it('applyTheme writes the selection and turns follow-system off', async () => {
    const service = await boot({ selectedThemeId: null, followSystemPreference: true });
    api.on('PUT', SELECTION, (body) => body);

    await service.applyTheme(orange.id);

    expect(api.calls('PUT', SELECTION).map((r) => r.body)).toEqual([
      { selectedThemeId: orange.id, followSystemPreference: false },
    ]);
    expect(service.effective()?.name).toBe('Orange');
    expect(service.selectedId()).toBe(orange.id);
  });

  it('setPreference("light") selects the built-in Light row', async () => {
    const service = await boot({ selectedThemeId: orange.id, followSystemPreference: false });
    api.on('PUT', SELECTION, (body) => body);

    await service.setPreference('light');

    expect(api.calls('PUT', SELECTION)[0]?.body).toEqual({
      selectedThemeId: light.id,
      followSystemPreference: false,
    });
    expect(document.documentElement.dataset['theme']).toBe('light');
  });

  it('setPreference("dark") selects the built-in Dark row and applies it', async () => {
    const service = await boot({ selectedThemeId: light.id, followSystemPreference: false });
    api.on('PUT', SELECTION, (body) => body);

    await service.setPreference('dark');

    expect(api.calls('PUT', SELECTION)[0]?.body).toEqual({
      selectedThemeId: dark.id,
      followSystemPreference: false,
    });
    expect(service.effective()?.name).toBe('Dark');
    expect(service.preference()).toBe('dark');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(styleText()).toContain('--r2m-accent: #7c5cbf;');
  });

  it('setPreference("system") flips the follow flag', async () => {
    const service = await boot({ selectedThemeId: orange.id, followSystemPreference: false });
    api.on('PUT', SELECTION, (body) => ({ selectedThemeId: orange.id, ...(body as object) }));

    await service.setPreference('system');

    expect(api.calls('PUT', SELECTION)[0]?.body).toEqual({ followSystemPreference: true });
    expect(service.preference()).toBe('system');
    expect(service.effective()?.name).toBe('Light');
  });

  it('keeps the compiled defaults and records the error when the host is unreachable', async () => {
    api.on('GET', THEMES, () => problem(503, 'down'));
    api.on('GET', SELECTION, { selectedThemeId: null, followSystemPreference: false });
    const service = new ThemeService();
    await service.load();

    expect(service.loaded()).toBe(true);
    expect(service.error()).toBeTruthy();
    expect(service.effective()).toBeNull();
    expect(document.getElementById('r2m-theme')).toBeNull();
    expect(document.documentElement.dataset['theme']).toBeUndefined();
  });

  it('delete clears the selection locally when the active theme is removed', async () => {
    const service = await boot({ selectedThemeId: orange.id, followSystemPreference: false });
    api.on('DELETE', `${THEMES}/${orange.id}`, undefined);
    api.on('GET', THEMES, [light, dark]);

    await service.delete(orange.id);

    expect(api.calls('DELETE', `${THEMES}/${orange.id}`)).toHaveLength(1);
    expect(service.selectedId()).toBeNull();
    expect(service.effective()?.name).toBe('Light');
  });

  describe('first-paint cache', () => {
    function prePaint(css: string, scheme: 'light' | 'dark') {
      document.documentElement.dataset['theme'] = scheme;
      const style = document.createElement('style');
      style.id = THEME_STYLE_ID;
      style.textContent = css;
      document.head.appendChild(style);
    }

    beforeEach(() => localStorage.clear());
    afterEach(() => localStorage.clear());

    it('caches the scheme and the exact stylesheet it applies', async () => {
      await boot({ selectedThemeId: orange.id, followSystemPreference: false });

      expect(JSON.parse(localStorage.getItem(THEME_CACHE_KEY)!)).toEqual({
        isDark: true,
        css: buildThemeStylesheet(orange),
      });
    });

    it('leaves what the boot script painted alone until the host answers', () => {
      prePaint('/* cached */', 'dark');

      new ThemeService();

      expect(document.documentElement.dataset['theme']).toBe('dark');
      expect(styleText()).toBe('/* cached */');
    });

    it("replaces the painted sheet with the host's theme, never a second sheet", async () => {
      prePaint('/* stale */', 'dark');

      await boot({ selectedThemeId: light.id, followSystemPreference: false });

      expect(document.querySelectorAll(`#${THEME_STYLE_ID}`)).toHaveLength(1);
      expect(styleText()).toBe(buildThemeStylesheet(light));
      expect(document.documentElement.dataset['theme']).toBe('light');
    });

    it('keeps the painted theme when the host is unreachable', async () => {
      prePaint('/* cached */', 'dark');
      api.on('GET', THEMES, () => problem(503, 'down'));
      api.on('GET', SELECTION, { selectedThemeId: null, followSystemPreference: false });

      await new ThemeService().load();

      expect(document.documentElement.dataset['theme']).toBe('dark');
      expect(styleText()).toBe('/* cached */');
    });

    it('clears the cache and the painted sheet when the host has no theme', async () => {
      prePaint('/* cached */', 'dark');
      localStorage.setItem(THEME_CACHE_KEY, '{"isDark":true,"css":"x"}');
      api.on('GET', THEMES, []);
      api.on('GET', SELECTION, { selectedThemeId: null, followSystemPreference: false });

      await new ThemeService().load();

      expect(localStorage.getItem(THEME_CACHE_KEY)).toBeNull();
      expect(document.getElementById(THEME_STYLE_ID)).toBeNull();
      expect(document.documentElement.dataset['theme']).toBeUndefined();
    });
  });
});
