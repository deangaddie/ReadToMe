/**
 * The last theme ThemeService applied, kept in localStorage only so the classic inline script in
 * `index.html` can paint it before the first frame, ahead of the host's answer. The host stays the
 * source of the selection: ThemeService overwrites whatever the script painted once it loads, so a
 * stale entry corrects itself on the same load. The script reads this key and creates the style
 * element with this id itself; `theme-cache.spec.ts` runs it against these constants.
 */
export const THEME_CACHE_KEY = 'r2m-theme-cache';
export const THEME_STYLE_ID = 'r2m-theme';

export interface CachedTheme {
  isDark: boolean;
  /** The stylesheet text ThemeService injects, exactly. */
  css: string;
}

export function writeThemeCache(theme: CachedTheme): void {
  try {
    localStorage.setItem(THEME_CACHE_KEY, JSON.stringify(theme));
  } catch {
    // Private window or blocked storage: the next load paints the OS scheme first, as without it.
  }
}

export function clearThemeCache(): void {
  try {
    localStorage.removeItem(THEME_CACHE_KEY);
  } catch {
    // As above.
  }
}
