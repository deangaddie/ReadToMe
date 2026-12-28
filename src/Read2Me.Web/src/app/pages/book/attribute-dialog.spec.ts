import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import type { CuePreviewDto } from '@app/api';
import { override, resetServices, use } from '@app/core/services';
import { ToastService } from '@app/ui/toast';
import { FakeApi, problem } from '../../../testing/fake-api';
import { settle } from '../../../testing/fake-navigation';
import type { AttributeScope } from './attribute';
import { AttributePrompt } from './attribute-dialog';

/**
 * The Attribute… dialog (#700): what each choice says it would do, over the book, a node and a
 * selection, which one it starts on, and that nothing opens when the preview can't be read.
 */
const PREVIEW = '/api/projects/dracula/attribution/cues/preview';
const BOOK: AttributeScope = { kind: 'book', volumeIds: ['v1', 'v2'] };
const NODE: AttributeScope = { kind: 'node', level: 'Chapter', id: 'c1', title: 'SCENE' };
const SELECTION: AttributeScope = { kind: 'selection', paragraphIds: ['p1', 'p2', 'p3'] };

let api: FakeApi;
let toasts: string[];

beforeEach(() => {
  resetServices();
  api = new FakeApi();
  api.install();
  toasts = [];
  override(ToastService, {
    problem: (p: { detail?: string }) => toasts.push(`problem: ${p.detail}`),
  } as unknown as ToastService);
});
afterEach(() => document.body.replaceChildren());

const preview = (overrides: Partial<CuePreviewDto> = {}): CuePreviewDto => ({
  unattributed: 0,
  lines: 0,
  skippedNoSpeaker: 0,
  linesWithAudio: 0,
  ...overrides,
});
const text = (el: Element | null) => el?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

async function open(scope: AttributeScope, p: Partial<CuePreviewDto>, script = false) {
  api.on('POST', PREVIEW, preview(p));
  const answer = use(AttributePrompt).ask('dracula', scope, script);
  await settle();
  const dialog = document.querySelector('r2m-attribute-dialog')!;
  await dialog.rendered();
  return {
    answer,
    dialog,
    title: text(dialog.querySelector('.r2m-dialog__title')),
    notes: Array.from(dialog.querySelectorAll('.attribute__note'), text),
    chosen: dialog.querySelector<HTMLInputElement>('input:checked')?.value,
  };
}

describe('Attribute… dialog', () => {
  it('names its two choices', async () => {
    const { dialog } = await open(BOOK, { unattributed: 1 });
    expect(
      Array.from(dialog.querySelectorAll('input[type=radio]'), (r) => r.getAttribute('aria-label')),
    ).toEqual(['Speakers and delivery cues', 'Delivery cues only']);
  });

  it('for the book: lines with no speaker, and what a cue run takes, discards and skips', async () => {
    const { title, notes, chosen } = await open(BOOK, {
      unattributed: 3,
      lines: 40,
      skippedNoSpeaker: 3,
      linesWithAudio: 12,
    });
    expect(api.calls('POST', PREVIEW).map((r) => r.body)).toEqual([{}]);
    expect(title).toBe('Attribute the whole book');
    expect(notes).toEqual([
      '3 lines have no speaker.',
      '40 lines with a speaker and no cue yet. No speaker changes. ' +
        '12 of them have audio, discarded where the cue changes. Skips 3 lines with no speaker.',
    ]);
    expect(chosen).toBe('speakers');
  });

  it('for a node of a book with a script: its name, and script lines that only lack a cue', async () => {
    const { title, notes, chosen } = await open(
      NODE,
      { unattributed: 1, lines: 1, skippedNoSpeaker: 1, linesWithAudio: 1 },
      true,
    );
    expect(api.calls('POST', PREVIEW).map((r) => r.body)).toEqual([
      { level: 'Chapter', nodeId: 'c1' },
    ]);
    expect(title).toBe('Attribute “SCENE”');
    expect(notes).toEqual([
      '1 line has no speaker. Script lines that only lack a cue get one too.',
      '1 line with a speaker and no cue yet. No speaker changes. ' +
        '1 of them has audio, discarded where the cue changes. Skips 1 line with no speaker.',
    ]);
    expect(chosen).toBe('speakers');
  });

  it('for a selection: which speakers are replaced and which are kept', async () => {
    const { title, notes, chosen } = await open(SELECTION, {
      unattributed: 1,
      lines: 2,
      skippedNoSpeaker: 1,
    });
    expect(api.calls('POST', PREVIEW).map((r) => r.body)).toEqual([
      { paragraphIds: ['p1', 'p2', 'p3'] },
    ]);
    expect(title).toBe('Attribute 3 selected paragraphs');
    expect(notes).toEqual([
      'Every selected line. Speakers already assigned are replaced; speakers printed in the script are kept.',
      '2 lines with a speaker, including any that have a cue. No speaker changes. Skips 1 line with no speaker.',
    ]);
    expect(chosen).toBe('speakers');
  });

  it.each([
    ['the book', BOOK],
    ['a node', NODE],
    ['a selection', SELECTION],
  ])('starts on Delivery cues only when every line of %s has a speaker', async (_name, scope) => {
    const { chosen } = await open(scope, { lines: 5 });
    expect(chosen).toBe('cues');
  });

  it.each([
    [NODE, 'No line is waiting for a delivery cue.'],
    [SELECTION, 'No line here can take a delivery cue.'],
  ])('says so when a cue run would take nothing', async (scope, note) => {
    const { notes } = await open(scope, {});
    expect(notes[1]).toBe(note);
  });

  it('Start answers the choice, Cancel nothing', async () => {
    const first = await open(BOOK, { unattributed: 3 });
    const cues = first.dialog.querySelector<HTMLInputElement>('input[value=cues]')!;
    cues.checked = true;
    cues.dispatchEvent(new Event('change'));
    first.dialog.querySelector<HTMLButtonElement>('[data-action=start-attribute]')!.click();
    expect(await first.answer).toBe('cues');

    const second = await open(BOOK, { unattributed: 3 });
    second.dialog.querySelector<HTMLButtonElement>('[data-action=cancel]')!.click();
    expect(await second.answer).toBeNull();
  });

  it('is a form: Enter on a choice submits it, and Cancel does not', async () => {
    const { answer, dialog } = await open(BOOK, { unattributed: 3 });
    const cues = dialog.querySelector<HTMLInputElement>('input[value=cues]')!;
    const form = cues.form!;
    expect(form.noValidate).toBe(true);
    expect(
      Array.from(dialog.querySelectorAll('button'), (b) => `${b.dataset['action']}: ${b.type}`),
    ).toEqual(['cancel: button', 'start-attribute: submit']);

    cues.checked = true;
    cues.dispatchEvent(new Event('change'));
    // What a browser does for Enter on a radio of a form with a submit button.
    form.requestSubmit();
    expect(await answer).toBe('cues');
  });

  it('a failed preview is a problem toast and no dialog; asking again works', async () => {
    api.on('POST', PREVIEW, () => problem(500, 'the book is locked'));
    expect(await use(AttributePrompt).ask('dracula', BOOK, false)).toBeNull();
    expect(document.querySelector('r2m-attribute-dialog')).toBeNull();
    expect(toasts).toEqual(['problem: the book is locked']);

    const { title } = await open(BOOK, {});
    expect(title).toBe('Attribute the whole book');
  });

  it('a second click while the preview is out opens one dialog', async () => {
    api.on('POST', PREVIEW, preview({ unattributed: 1 }));
    void use(AttributePrompt).ask('dracula', BOOK, false);
    expect(await use(AttributePrompt).ask('dracula', BOOK, false)).toBeNull();
    await settle();
    expect(document.querySelectorAll('r2m-attribute-dialog')).toHaveLength(1);
  });
});
