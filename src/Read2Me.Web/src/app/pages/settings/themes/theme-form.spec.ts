import { describe, expect, it } from 'bun:test';
import { readFileSync } from 'node:fs';
import type { AppTheme } from '@app/api';
import { PALETTE_DEFAULTS } from '../../../../testing/themes';
import {
  DEFAULT_DRAFT,
  SCHEME_DEFAULTS,
  type ThemeDraft,
  contrastWarnings,
  fromDraft,
  isDraftValid,
  sameDraft,
  toDraft,
  validateDraft,
} from './theme-form';

describe('theme form', () => {
  it('requires a name and valid primary/secondary', () => {
    expect(validateDraft({ ...DEFAULT_DRAFT, name: '  ' })).toEqual({ name: 'Name is required' });
    expect(validateDraft({ ...DEFAULT_DRAFT, name: 'x', primary: 'orange' })).toEqual({
      primary: 'Use #rgb or #rrggbb',
    });
    expect(isDraftValid({ ...DEFAULT_DRAFT, name: 'x' })).toBe(true);
  });

  it('accepts blank optional colours but rejects malformed ones', () => {
    expect(isDraftValid({ ...DEFAULT_DRAFT, name: 'x', surface: '' })).toBe(true);
    expect(isDraftValid({ ...DEFAULT_DRAFT, name: 'x', surface: '#abc' })).toBe(true);
    expect(validateDraft({ ...DEFAULT_DRAFT, name: 'x', surface: '#abcd' })).toEqual({
      surface: 'Use #rgb or #rrggbb, or clear',
    });
  });

  it('round-trips a theme through the draft, normalising hex and blanking to null', () => {
    const theme: AppTheme = {
      ...PALETTE_DEFAULTS,
      id: 4,
      name: 'Sunset',
      isBuiltIn: false,
      isDark: false,
      primary: '#FF6F61',
      secondary: '#FB3',
      background: '#FFF5F2',
      surface: null,
    };
    const draft = toDraft(theme);
    expect(draft.primary).toBe('#ff6f61');
    expect(draft.secondary).toBe('#ffbb33');
    expect(draft.surface).toBe('');

    const body = fromDraft({ ...draft, name: ' Sunset 2 ', textPrimary: '  ' });
    expect(body.name).toBe('Sunset 2');
    expect(body.background).toBe('#fff5f2');
    expect(body.surface).toBeNull();
    expect(body.textPrimary).toBeNull();
  });
});

describe('sameDraft', () => {
  it('is true for equal values and false when any field differs', () => {
    expect(sameDraft(DEFAULT_DRAFT, { ...DEFAULT_DRAFT })).toBe(true);
    expect(sameDraft(DEFAULT_DRAFT, { ...DEFAULT_DRAFT, name: 'x' })).toBe(false);
    expect(sameDraft(DEFAULT_DRAFT, { ...DEFAULT_DRAFT, isDark: true })).toBe(false);
    expect(sameDraft(DEFAULT_DRAFT, { ...DEFAULT_DRAFT, textSecondary: '#000' })).toBe(false);
  });
});

describe('contrastWarnings', () => {
  const draft = (over: Partial<ThemeDraft>): ThemeDraft => ({
    ...DEFAULT_DRAFT,
    name: 'x',
    ...over,
  });
  const messages = (d: ThemeDraft) => contrastWarnings(d).map((w) => `${w.key}: ${w.message}`);

  it('passes the defaults in both schemes, bar the default primary as link text on the dark background', () => {
    expect(contrastWarnings(draft({}))).toEqual([]);
    expect(messages(draft({ isDark: true, primary: '#abc7ff' }))).toEqual([]);
    expect(messages(draft({ isDark: true }))).toEqual([
      'primary: Primary as link text on Background is 3:1, below 4.5:1',
    ]);
  });

  it('warns a yellow primary on white as link text and as a boundary', () => {
    expect(contrastWarnings(draft({ primary: '#ffff00', background: '#ffffff' }))).toEqual([
      {
        key: 'primary',
        id: 'theme-primary-contrast-link',
        message: 'Primary as link text on Background is 1:1, below 4.5:1',
      },
      {
        key: 'primary',
        id: 'theme-primary-contrast-boundary',
        message: 'Primary as a boundary on Background is 1:1, below 3:1',
      },
    ]);
  });

  it('warns only the link pair for a primary between 3:1 and 4.5:1', () => {
    // #2f9e44 on white is about 3.4:1.
    expect(messages(draft({ primary: '#2f9e44', background: '#ffffff' }))).toEqual([
      'primary: Primary as link text on Background is 3.4:1, below 4.5:1',
    ]);
  });

  it('warns dark text on a dark background and on a dark surface, against the defaults when blank', () => {
    expect(
      messages(
        draft({ isDark: true, primary: '#abc7ff', textPrimary: '#333333', background: '#222222' }),
      ),
    ).toEqual([
      'textPrimary: Text on Background is 1.2:1, below 4.5:1',
      'textPrimary: Text on Surface is 1.2:1, below 4.5:1',
    ]);
    // A blank text colour is the palette's: light-scheme text on a custom dark surface.
    expect(messages(draft({ surface: '#000000' }))).toEqual([
      'textPrimary: Text on Surface is 1.2:1, below 4.5:1',
      'textSecondary: Secondary text on Surface is 2.2:1, below 4.5:1',
    ]);
  });

  it('rounds the ratio down, so a pair just under the minimum never reads as meeting it', () => {
    // #777777 on white is 4.48:1.
    expect(
      messages(draft({ textSecondary: '#777777', background: '#ffffff', surface: '#ffffff' })),
    ).toEqual([
      'textSecondary: Secondary text on Background is 4.4:1, below 4.5:1',
      'textSecondary: Secondary text on Surface is 4.4:1, below 4.5:1',
    ]);
  });

  it('skips a pair with a malformed colour: its hex error covers it', () => {
    expect(contrastWarnings(draft({ primary: '#ff', textPrimary: 'grey' }))).toEqual([]);
    expect(contrastWarnings(draft({ background: 'nope', primary: '#ffff00' }))).toEqual([]);
  });

  it('keeps the palette defaults in step with global.css', () => {
    const css = readFileSync(new URL('../../../../styles/global.css', import.meta.url), 'utf8');
    const token = (name: string) => {
      const m = new RegExp(`${name}: light-dark\\((#[0-9a-f]{6}), (#[0-9a-f]{6})\\)`).exec(css);
      return m ? { light: m[1], dark: m[2] } : null;
    };
    expect({
      background: token('--r2m-surface'),
      surface: token('--r2m-surface-container'),
      textPrimary: token('--r2m-text'),
      textSecondary: token('--r2m-text-muted'),
    }).toEqual(SCHEME_DEFAULTS);
  });
});
