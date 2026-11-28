import type { AppTheme } from '@app/api';
import { contrastRatio, isHexColour, normalizeHex } from '@app/theme/theme-css';

/** Editable copy of a theme; optional colours are '' while blank so inputs stay controlled. */
export interface ThemeDraft {
  name: string;
  isDark: boolean;
  primary: string;
  secondary: string;
  background: string;
  surface: string;
  appbarBackground: string;
  drawerBackground: string;
  textPrimary: string;
  textSecondary: string;
}

export type OptionalColourKey = Exclude<
  keyof ThemeDraft,
  'name' | 'isDark' | 'primary' | 'secondary'
>;

export const OPTIONAL_COLOURS: { key: OptionalColourKey; label: string; hint: string }[] = [
  { key: 'background', label: 'Background', hint: 'Page background' },
  { key: 'surface', label: 'Surface', hint: 'Cards, drawers, menus' },
  { key: 'appbarBackground', label: 'App bar', hint: 'Top bar background' },
  { key: 'drawerBackground', label: 'Nav rail', hint: 'Navigation rail background' },
  { key: 'textPrimary', label: 'Text', hint: 'Primary text colour' },
  { key: 'textSecondary', label: 'Secondary text', hint: 'Muted labels and hints' },
];

export const DEFAULT_DRAFT: ThemeDraft = {
  name: '',
  isDark: false,
  primary: '#594ae2',
  secondary: '#ff4081',
  background: '',
  surface: '',
  appbarBackground: '',
  drawerBackground: '',
  textPrimary: '',
  textSecondary: '',
};

export function toDraft(theme: AppTheme): ThemeDraft {
  return {
    name: theme.name,
    isDark: theme.isDark,
    primary: normalizeHex(theme.primary),
    secondary: normalizeHex(theme.secondary),
    background: theme.background ? normalizeHex(theme.background) : '',
    surface: theme.surface ? normalizeHex(theme.surface) : '',
    appbarBackground: theme.appbarBackground ? normalizeHex(theme.appbarBackground) : '',
    drawerBackground: theme.drawerBackground ? normalizeHex(theme.drawerBackground) : '',
    textPrimary: theme.textPrimary ? normalizeHex(theme.textPrimary) : '',
    textSecondary: theme.textSecondary ? normalizeHex(theme.textSecondary) : '',
  };
}

/** Draft → API body; blank optionals become null so the host stores "use palette default". */
export function fromDraft(draft: ThemeDraft): Omit<AppTheme, 'id' | 'isBuiltIn'> {
  const optional = (v: string) => (v.trim() ? normalizeHex(v) : null);
  return {
    name: draft.name.trim(),
    isDark: draft.isDark,
    primary: normalizeHex(draft.primary),
    secondary: normalizeHex(draft.secondary),
    background: optional(draft.background),
    surface: optional(draft.surface),
    appbarBackground: optional(draft.appbarBackground),
    drawerBackground: optional(draft.drawerBackground),
    textPrimary: optional(draft.textPrimary),
    textSecondary: optional(draft.textSecondary),
  };
}

export type ThemeDraftErrors = Partial<Record<keyof ThemeDraft, string>>;

/** Same rules as the host's validation, so a valid form never round-trips a 400. */
export function validateDraft(draft: ThemeDraft): ThemeDraftErrors {
  const errors: ThemeDraftErrors = {};
  if (!draft.name.trim()) errors.name = 'Name is required';
  if (!isHexColour(draft.primary)) errors.primary = 'Use #rgb or #rrggbb';
  if (!isHexColour(draft.secondary)) errors.secondary = 'Use #rgb or #rrggbb';
  for (const { key } of OPTIONAL_COLOURS) {
    const value = draft[key];
    if (value.trim() && !isHexColour(value)) errors[key] = 'Use #rgb or #rrggbb, or clear';
  }
  return errors;
}

export function isDraftValid(draft: ThemeDraft): boolean {
  return Object.keys(validateDraft(draft)).length === 0;
}

/** True when the two drafts hold the same values: the editor's "nothing changed yet" test. */
export function sameDraft(a: ThemeDraft, b: ThemeDraft): boolean {
  return (Object.keys(a) as (keyof ThemeDraft)[]).every((key) => a[key] === b[key]);
}

/**
 * What a blank Background, Surface, Text or Secondary text falls back to: the `light-dark()` values
 * of `--r2m-surface`, `--r2m-surface-container`, `--r2m-text` and `--r2m-text-muted` in
 * `global.css` (a spec keeps them in step), picked by the theme's scheme.
 */
export const SCHEME_DEFAULTS = {
  background: { light: '#f9f9ff', dark: '#111318' },
  surface: { light: '#ededf4', dark: '#1d2024' },
  textPrimary: { light: '#1a1b1f', dark: '#e2e2e9' },
  textSecondary: { light: '#44474e', dark: '#c4c6d0' },
} as const;

/** A colour pair below its minimum contrast, shown under (and describing) its foreground's row. */
export interface ContrastWarning {
  key: 'primary' | 'textPrimary' | 'textSecondary';
  id: string;
  message: string;
}

/** One pair the editor measures: a foreground on a backdrop, the minimum and how a warning names it. */
interface ContrastPair {
  fore: ContrastWarning['key'];
  back: 'background' | 'surface';
  /** The warning id's suffix: `theme-<fore>-contrast-<slug>`. */
  slug: string;
  /** "<label> on <Background|Surface> is 2.1:1, below 4.5:1". */
  label: string;
  minimum: number;
}

const CONTRAST_PAIRS: readonly ContrastPair[] = [
  { fore: 'textPrimary', back: 'background', slug: 'background', label: 'Text', minimum: 4.5 },
  { fore: 'textPrimary', back: 'surface', slug: 'surface', label: 'Text', minimum: 4.5 },
  {
    fore: 'textSecondary',
    back: 'background',
    slug: 'background',
    label: 'Secondary text',
    minimum: 4.5,
  },
  {
    fore: 'textSecondary',
    back: 'surface',
    slug: 'surface',
    label: 'Secondary text',
    minimum: 4.5,
  },
  {
    fore: 'primary',
    back: 'background',
    slug: 'link',
    label: 'Primary as link text',
    minimum: 4.5,
  },
  {
    fore: 'primary',
    back: 'background',
    slug: 'boundary',
    label: 'Primary as a boundary',
    minimum: 3,
  },
];

/**
 * The colour pairs the draft puts below their WCAG minimum ({@link CONTRAST_PAIRS}), as the theme
 * will apply them: a blank colour is its scheme default, a malformed one is skipped (its hex error
 * covers it). Text and Secondary text on Background and on Surface need 4.5:1; Primary on
 * Background needs 4.5:1 as link text and 3:1 as a boundary. Advisory only: never part of
 * {@link validateDraft}.
 */
export function contrastWarnings(draft: ThemeDraft): ContrastWarning[] {
  const scheme = draft.isDark ? 'dark' : 'light';
  const colour = (key: ContrastPair['fore'] | ContrastPair['back']): string | null => {
    const value = draft[key].trim();
    if (!value) return key === 'primary' ? null : SCHEME_DEFAULTS[key][scheme];
    return isHexColour(value) ? normalizeHex(value) : null;
  };
  return CONTRAST_PAIRS.flatMap(({ fore, back, slug, label, minimum }) => {
    const front = colour(fore);
    const behind = colour(back);
    if (!front || !behind) return [];
    const ratio = contrastRatio(front, behind);
    if (ratio >= minimum) return [];
    // Rounded down, so 4.48 reads 4.4:1 and never looks like it meets 4.5:1.
    const shown = Math.floor(ratio * 10) / 10;
    const under = back === 'background' ? 'Background' : 'Surface';
    return [
      {
        key: fore,
        id: `theme-${fore}-contrast-${slug}`,
        message: `${label} on ${under} is ${shown}:1, below ${minimum}:1`,
      },
    ];
  });
}
