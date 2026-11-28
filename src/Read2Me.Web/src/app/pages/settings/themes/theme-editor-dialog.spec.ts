import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import type { AppTheme } from '@app/api';
import { PALETTE_DEFAULTS } from '../../../../testing/themes';
import { override, resetServices } from '@app/core/services';
import { ConfirmService, type ConfirmOptions } from '@app/ui/dialogs';
import { settle } from '../../../../testing/fake-navigation';
import { FakeTimers } from '../../../../testing/fake-timers';
import { ERROR_ANNOUNCE_DELAY_MS } from '@app/ui/field';
import {
  type ThemeEditorDialog,
  type ThemeEditorResult,
  openThemeEditorDialog,
} from './theme-editor-dialog';
import './theme-editor-dialog';

/** The editor's content element on its own: the dialog chrome is the browser's and E2E's. */
const orange: AppTheme = {
  ...PALETTE_DEFAULTS,
  id: 10,
  name: 'Orange',
  isBuiltIn: false,
  isDark: true,
  primary: '#FF9900',
  secondary: '#00aaff',
  surface: '#222222',
};

let closed: (ThemeEditorResult | undefined)[];

beforeEach(() => {
  resetServices();
  closed = [];
});
let timers: FakeTimers | undefined;
afterEach(() => {
  timers?.restore();
  timers = undefined;
  delete document.ariaNotify;
  document.body.replaceChildren();
});

// happy-dom has no ariaNotify: record what the announcer says.
function spyAnnouncer(): string[] {
  const said: string[] = [];
  document.ariaNotify = (text: string) => void said.push(text);
  return said;
}

async function mount(theme?: AppTheme) {
  const el = document.createElement('r2m-theme-editor-dialog') as ThemeEditorDialog;
  el.data = theme ? { theme } : {};
  el.addEventListener('r2m-close', (e) =>
    closed.push((e as CustomEvent<ThemeEditorResult>).detail),
  );
  document.body.append(el);
  await el.rendered();
  return el;
}

const hex = (el: Element, label: string) =>
  el.querySelector<HTMLInputElement>(`input[aria-label="${label} hex"]`)!;
const save = (el: Element) => el.querySelector<HTMLButtonElement>('[data-action="save-theme"]')!;

async function type(el: ThemeEditorDialog, input: HTMLInputElement, value: string) {
  input.value = value;
  input.dispatchEvent(new Event('input'));
  await el.rendered();
}

describe('r2m-theme-editor-dialog', () => {
  it('New starts from the defaults with Create an enabled submit', async () => {
    const el = await mount();
    expect(el.querySelector('.r2m-dialog__title')?.textContent).toBe('New theme');
    expect(save(el).textContent?.trim()).toBe('Create');
    expect(save(el).type).toBe('submit');
    expect(save(el).closest('form')).not.toBeNull();
    expect(el.querySelector<HTMLButtonElement>('.editor__cancel')!.type).toBe('button');
    expect(save(el).disabled).toBe(false);
    expect(el.querySelector('[data-role="advanced"]')).toBeNull();

    await type(el, el.querySelector<HTMLInputElement>('input[name="name"]')!, 'Sunset');
    expect(save(el).disabled).toBe(false);

    save(el).click();
    expect(closed).toEqual([
      {
        name: 'Sunset',
        isDark: false,
        primary: '#594ae2',
        secondary: '#ff4081',
        background: null,
        surface: null,
        appbarBackground: null,
        drawerBackground: null,
        textPrimary: null,
        textSecondary: null,
      },
    ]);
  });

  it('Create with no name shows the error, focuses Name and closes with nothing', async () => {
    const el = await mount();
    const name = el.querySelector<HTMLInputElement>('input[name="name"]')!;
    save(el).click();
    await settle();
    await el.rendered();
    expect(el.querySelector('.editor__name .r2m-field__error')?.textContent).toBe(
      'Name is required',
    );
    expect(document.activeElement).toBe(name);
    expect(closed).toEqual([]);
  });

  it('a hex error waits for blur, then describes the input, marks it invalid and is announced once', async () => {
    const said = spyAnnouncer();
    timers = new FakeTimers().install();
    const el = await mount(orange);
    await type(el, hex(el, 'Primary'), '#1');
    expect(el.querySelector('[data-colour="primary"] .editor__error')).toBeNull();
    expect(hex(el, 'Primary').getAttribute('aria-invalid')).toBe('false');

    hex(el, 'Primary').dispatchEvent(new Event('blur'));
    await el.rendered();
    const error = el.querySelector('[data-colour="primary"] .editor__error')!;
    expect(error.textContent).toBe('Use #rgb or #rrggbb');
    expect(error.getAttribute('role')).toBeNull();
    expect(hex(el, 'Primary').getAttribute('aria-invalid')).toBe('true');
    expect(hex(el, 'Primary').getAttribute('aria-describedby')).toBe(error.id);
    await timers.advance(ERROR_ANNOUNCE_DELAY_MS);
    expect(said).toEqual(['Primary: Use #rgb or #rrggbb']);

    await type(el, hex(el, 'Primary'), '#12');
    await timers.advance(ERROR_ANNOUNCE_DELAY_MS);
    expect(said).toHaveLength(1);

    await type(el, hex(el, 'Primary'), '#123');
    expect(el.querySelector('[data-colour="primary"] .editor__error')).toBeNull();
    expect(hex(el, 'Primary').getAttribute('aria-invalid')).toBe('false');
  });

  it('a custom theme edits in place with its advanced colours shown; a bad hex stops Save at that field', async () => {
    const el = await mount(orange);
    expect(el.querySelector('.r2m-dialog__title')?.textContent).toBe('Edit Orange');
    expect(save(el).textContent?.trim()).toBe('Save');
    expect(el.querySelector('[data-role="advanced"]')).not.toBeNull();
    expect(hex(el, 'Primary').value).toBe('#ff9900');
    expect(hex(el, 'Surface').value).toBe('#222222');

    await type(el, hex(el, 'Surface'), 'grey');
    save(el).click();
    await settle();
    await el.rendered();
    expect(el.querySelector('[data-colour="surface"] .editor__error')?.textContent).toBe(
      'Use #rgb or #rrggbb, or clear',
    );
    expect(document.activeElement).toBe(hex(el, 'Surface'));
    expect(closed).toEqual([]);

    await type(el, hex(el, 'Primary'), '#F90');
    el.querySelector<HTMLButtonElement>('button[aria-label="Clear Surface"]')!.click();
    await el.rendered();
    expect(hex(el, 'Surface').value).toBe('');
    save(el).click();
    expect(closed[0]).toMatchObject({ name: 'Orange', primary: '#ff9900', surface: null });
  });

  it('a bad advanced colour hidden behind the toggle is revealed and focused on submit', async () => {
    const el = await mount(orange);
    await type(el, hex(el, 'Surface'), 'grey');
    el.querySelector<HTMLButtonElement>('[data-action="toggle-advanced"]')!.click();
    await el.rendered();
    expect(el.querySelector('[data-role="advanced"]')).toBeNull();

    save(el).click();
    await settle();
    await el.rendered();
    expect(el.querySelector('[data-role="advanced"]')).not.toBeNull();
    expect(document.activeElement).toBe(hex(el, 'Surface'));
    expect(closed).toEqual([]);
  });

  it('a built-in opens as a copy named after it', async () => {
    const el = await mount({ ...orange, id: 1, name: 'Light', isBuiltIn: true });
    expect(el.querySelector('.r2m-dialog__title')?.textContent).toBe('Copy of Light');
    expect(el.querySelector<HTMLInputElement>('input[name="name"]')!.value).toBe('Light copy');
    expect(save(el).textContent?.trim()).toBe('Create');
  });

  describe('contrast warnings', () => {
    const warnings = (el: Element, key: string) =>
      [...el.querySelectorAll(`[data-colour="${key}"] .editor__warning`)].map((w) => ({
        id: w.id,
        text: w.querySelector(':scope > span:last-child')?.textContent,
      }));
    const picker = (el: Element, label: string) =>
      el.querySelector<HTMLInputElement>(`input[aria-label="${label} colour"]`)!;

    it('a yellow primary on white warns as link text and as a boundary, described by the primary inputs', async () => {
      const said = spyAnnouncer();
      timers = new FakeTimers().install();
      const el = await mount({
        ...orange,
        isDark: false,
        primary: '#1a4fa0',
        surface: null,
        background: '#ffffff',
      });
      expect(warnings(el, 'primary')).toEqual([]);

      await type(el, hex(el, 'Primary'), '#ffff00');
      expect(warnings(el, 'primary')).toEqual([
        {
          id: 'theme-primary-contrast-link',
          text: 'Primary as link text on Background is 1:1, below 4.5:1',
        },
        {
          id: 'theme-primary-contrast-boundary',
          text: 'Primary as a boundary on Background is 1:1, below 3:1',
        },
      ]);
      const ids = 'theme-primary-contrast-link theme-primary-contrast-boundary';
      expect(hex(el, 'Primary').getAttribute('aria-describedby')).toBe(ids);
      expect(picker(el, 'Primary').getAttribute('aria-describedby')).toBe(ids);
      expect(hex(el, 'Primary').getAttribute('aria-invalid')).toBe('false');
      const line = el.querySelector('#theme-primary-contrast-link')!;
      expect(line.getAttribute('role')).toBeNull();
      expect(line.getAttribute('aria-live')).toBeNull();

      hex(el, 'Primary').dispatchEvent(new Event('blur'));
      await timers.advance(ERROR_ANNOUNCE_DELAY_MS * 2);
      expect(said).toEqual([]);

      await type(el, hex(el, 'Primary'), '#1a4fa0');
      expect(warnings(el, 'primary')).toEqual([]);
      expect(hex(el, 'Primary').hasAttribute('aria-describedby')).toBe(false);
      expect(picker(el, 'Primary').hasAttribute('aria-describedby')).toBe(false);
    });

    it('dark text on a dark background warns beside Text with its hint, and goes when fixed', async () => {
      const el = await mount(orange);
      await type(el, hex(el, 'Text'), '#333333');
      expect(warnings(el, 'textPrimary').map((w) => w.text)).toEqual([
        'Text on Background is 1.4:1, below 4.5:1',
        'Text on Surface is 1.2:1, below 4.5:1',
      ]);
      expect(hex(el, 'Text').getAttribute('aria-describedby')).toBe(
        'theme-textPrimary-hint theme-textPrimary-contrast-background theme-textPrimary-contrast-surface',
      );

      await type(el, hex(el, 'Text'), '#eeeeee');
      expect(warnings(el, 'textPrimary')).toEqual([]);
      expect(hex(el, 'Text').getAttribute('aria-describedby')).toBe('theme-textPrimary-hint');
    });

    it('never blocks Save', async () => {
      const el = await mount(orange);
      await type(el, hex(el, 'Text'), '#333333');
      expect(el.querySelectorAll('.editor__warning').length).toBeGreaterThan(0);
      expect(save(el).disabled).toBe(false);
      save(el).click();
      expect(closed[0]).toMatchObject({ name: 'Orange', textPrimary: '#333333' });
    });
  });

  it('the advanced toggle reveals the optional colours', async () => {
    const el = await mount();
    el.querySelector<HTMLButtonElement>('[data-action="toggle-advanced"]')!.click();
    await el.rendered();
    expect(el.querySelectorAll('[data-role="advanced"] .editor__colour').length).toBe(6);
  });

  describe('closing with unsaved changes', () => {
    let asked: ConfirmOptions[];
    let discard: boolean;

    beforeEach(() => {
      asked = [];
      discard = false;
      override(ConfirmService, {
        confirm: async (options: ConfirmOptions) => {
          asked.push(options);
          return discard;
        },
      } as unknown as ConfirmService);
    });

    async function open(theme?: AppTheme) {
      const result = openThemeEditorDialog(theme ? { theme } : {});
      await Promise.resolve();
      const el = document.querySelector<ThemeEditorDialog>('r2m-theme-editor-dialog')!;
      await el.rendered();
      return { result, el };
    }

    const cancel = (el: Element) => el.querySelector<HTMLButtonElement>('.editor__cancel')!.click();
    const escape = (el: Element) =>
      el.closest('dialog')!.dispatchEvent(new Event('cancel', { cancelable: true }));

    it('Cancel and Escape close without asking while nothing has changed', async () => {
      const first = await open(orange);
      cancel(first.el);
      expect(await first.result).toBeNull();

      const second = await open();
      escape(second.el);
      expect(await second.result).toBeNull();
      expect(asked).toEqual([]);
    });

    it('asks before Cancel or Escape discard a changed draft, and Keep stays open', async () => {
      const { result, el } = await open(orange);
      await type(el, el.querySelector<HTMLInputElement>('input[name="name"]')!, 'Tangerine');

      cancel(el);
      await settle();
      escape(el);
      await settle();
      expect(asked.map((o) => [o.title, o.destructive])).toEqual([
        ['Discard changes?', true],
        ['Discard changes?', true],
      ]);
      expect(el.closest('dialog')?.open).toBe(true);
      expect(el.draft().name).toBe('Tangerine');

      discard = true;
      escape(el);
      expect(await result).toBeNull();
    });

    it('a change typed back to how it opened counts as nothing changed', async () => {
      const { result, el } = await open();
      const name = el.querySelector<HTMLInputElement>('input[name="name"]')!;
      await type(el, name, 'Sunset');
      await type(el, name, '');
      cancel(el);
      expect(await result).toBeNull();
      expect(asked).toEqual([]);
    });
  });
});
