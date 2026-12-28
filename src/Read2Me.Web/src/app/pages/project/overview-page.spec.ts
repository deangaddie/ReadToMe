import { afterEach, beforeEach, describe, expect, it, mock } from 'bun:test';
import {
  type AssemblyOutputDto,
  type ProjectDetailDto,
  type ProjectStatusDto,
  StepView,
  VIEWING_READ_ONLY,
} from '@app/api';
import { Router, type RouteDef } from '@app/core/router';
import { override, resetServices, use } from '@app/core/services';
import { Preflight } from '@app/shared/preflight';
import { type ConfirmOptions, ConfirmService } from '@app/ui/dialogs';
import { ProjectGuide } from '@app/shell/project-guide';
import { ToastService } from '@app/ui/toast';
import { answerAttribute, attributeDialogTitle } from '../../../testing/attribute-dialog';
import { FakeApi, problem } from '../../../testing/fake-api';
import { FakeLive } from '../../../testing/fake-live';
import { type FakeNavigation, installNavigation, settle } from '../../../testing/fake-navigation';
import { ordinaryRereadAction, rereadAction, scriptRereadAction } from '../book/book-actions';
import type { OverviewPage } from './overview-page';
import './project-shell';
import { ProjectStore, formatBuildDate } from './project-store';
import './overview-page';
import { blockedWith, isOff } from '../../../testing/description';

const BASE = '/api/projects/dracula';

const DETAIL: ProjectDetailDto = {
  folderName: 'dracula',
  title: 'Dracula',
  bookTitle: 'Dracula',
  author: 'Bram Stoker',
  filename: 'dracula.epub',
  fileType: 'Epub',
  coverImage: null,
  narratorOnlyMode: true,
  series: null,
  narrator: { characterId: 'w', displayName: 'Watson', isLinked: true },
  scriptFound: null,
  detectScripts: true,
};

const SCRIPT: ProjectDetailDto = {
  ...DETAIL,
  scriptFound: {
    chapters: [
      {
        id: 'c1',
        title: 'SCENE',
        partTitle: null,
        speeches: 5,
        unattributed: 0,
        cues: 0,
        narratedDirections: 0,
        labels: [{ label: 'LANE.', count: 5, speaker: 'Lane' }],
      },
    ],
  },
};

function status(overrides: Partial<ProjectStatusDto> = {}): ProjectStatusDto {
  return {
    hasContent: true,
    characters: 2,
    charactersWithLines: 2,
    readyVoices: 1,
    items: { total: 8, withAudio: 2, unattributed: 3 },
    attribution: { remaining: 3, processing: false, queued: 0 },
    waitingCues: { lines: 0, scriptLines: 0 },
    audio: { remaining: 4 },
    review: 0,
    volumeIds: ['v1', 'v2'],
    nodes: {
      v1: {
        attributionRemaining: 2,
        audioRemaining: 2,
        review: 0,
        attributionProcessing: false,
        attributionQueued: 0,
        isDone: false,
      },
      v2: {
        attributionRemaining: 1,
        audioRemaining: 2,
        review: 0,
        attributionProcessing: false,
        attributionQueued: 0,
        isDone: false,
      },
    },
    pauseParagraphs: 0,
    checkpoints: {},
    revision: 1,
    ...overrides,
  };
}

const ROUTES: RouteDef[] = [
  {
    path: 'projects/:folder',
    tag: 'r2m-project-shell',
    children: [{ path: '', tag: 'r2m-overview-page' }],
  },
];

let api: FakeApi;
let navigation: FakeNavigation;
let live: FakeLive;
let toasts: string[];
let ensureReady: ReturnType<typeof mock>;
/** Every confirm the page asked for, answered with {@link confirmAnswer}. */
let confirms: ConfirmOptions[];
let confirmAnswer: boolean;

beforeEach(() => {
  resetServices();
  api = new FakeApi();
  api.install();
  live = new FakeLive().install();
  toasts = [];
  ensureReady = mock(async () => true);
  override(Preflight, { ensureReady } as unknown as Preflight);
  confirms = [];
  confirmAnswer = true;
  override(ConfirmService, {
    confirm: async (o: ConfirmOptions) => {
      confirms.push(o);
      return confirmAnswer;
    },
  } as unknown as ConfirmService);
  override(ToastService, {
    success: (m: string) => toasts.push(m),
    warn: (m: string) => toasts.push(m),
    problem: (p: { detail?: string }) => toasts.push(`problem: ${p.detail}`),
  } as unknown as ToastService);
});
afterEach(() => document.body.replaceChildren());

/** The overview under the project shell, through a root outlet as in the app. */
async function render(
  s = status(),
  outputs: AssemblyOutputDto[] = [],
  detail: ProjectDetailDto = DETAIL,
) {
  api.on('GET', BASE, detail).on('GET', `${BASE}/status`, s);
  api.on('GET', `${BASE}/assembly/outputs`, outputs);
  navigation = installNavigation('projects/dracula');
  const router = new Router();
  override(Router, router);
  router.start(ROUTES, async () => true);
  const outlet = document.createElement('r2m-outlet');
  document.body.append(outlet);
  for (let i = 0; i < 4; i++) await settle();
  const page = outlet.querySelector<OverviewPage>('r2m-overview-page');
  if (!page) throw new Error('the overview page did not render');
  await page.rendered();
  return page;
}

const button = (el: Element, action: string) =>
  el.querySelector<HTMLButtonElement>(`[data-action="${action}"]`)!;
const text = (el: Element | null) => el?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

describe('r2m-overview-page', () => {
  it('shows the stepper and the project card side by side', async () => {
    const page = await render();
    expect(page.querySelectorAll('.r2m-pipeline__step').length).toBe(9);
    expect(text(page.querySelector('[data-step="Speakers"]'))).toContain('3 paragraphs unassigned');
    const details = page.querySelector('r2m-project-details-panel')!;
    expect(details.textContent).toContain('Narrated by Watson');
    expect(details.textContent).toContain('dracula.epub');
    expect(details.querySelector('a.details__cast-link')?.getAttribute('href')).toBe(
      'projects/dracula/cast/w',
    );
    expect(details.querySelector<HTMLInputElement>('input[name=narratorOnly]')?.checked).toBe(true);
  });

  it('viewing a History step, the rows still open pages but nothing on the page changes the project (ticket 32)', async () => {
    use(StepView).view('dracula', 's8');
    const page = await render(
      status({
        checkpoints: {
          Structure: { state: 'Confirmed', stale: false, at: '2026-10-17T09:00:00Z' },
        },
      }),
      [],
      { ...DETAIL, coverImage: 'cover.jpg' },
    );

    expect(isOff(button(page, 'openCast')!)).toBe(false);
    for (const action of ['reread', 'attribute']) {
      expect(blockedWith(button(page, action))).toBe(VIEWING_READ_ONLY);
    }
    const pills = Array.from(page.querySelectorAll<HTMLButtonElement>('[data-checkpoint]'));
    expect(pills.length).toBeGreaterThan(0);
    expect(pills.every((p) => blockedWith(p) === VIEWING_READ_ONLY)).toBe(true);

    const details = page.querySelector('r2m-project-details-panel')!;
    expect(details.querySelector('img.details__image')?.getAttribute('src')).toContain('at=s8');
    expect(details.querySelector('r2m-file-drop')?.block).toEqual({ reason: VIEWING_READ_ONLY });
    const remove = details.querySelector<HTMLButtonElement>('.details__remove-cover')!;
    expect(blockedWith(remove)).toBe(VIEWING_READ_ONLY);
    for (const edit of details.querySelectorAll('r2m-inline-edit')) {
      expect(edit.block).toEqual({ reason: VIEWING_READ_ONLY });
    }
    expect(blockedWith(details.querySelector('input[name=narratorOnly]'))).toBe(VIEWING_READ_ONLY);
  });

  it('Remove cover asks a red confirm first (guidance-primitives 14), then DELETEs and refetches', async () => {
    api
      .on('GET', BASE, { ...DETAIL, coverImage: 'cover.jpg' })
      .on('GET', `${BASE}/status`, status());
    api.on('GET', `${BASE}/assembly/outputs`, []);
    api.on('DELETE', `${BASE}/cover`, undefined);
    navigation = installNavigation('projects/dracula');
    const router = new Router();
    override(Router, router);
    router.start(ROUTES, async () => true);
    const outlet = document.createElement('r2m-outlet');
    document.body.append(outlet);
    for (let i = 0; i < 4; i++) await settle();
    const details = outlet.querySelector('r2m-project-details-panel')!;
    await details.rendered();
    const remove = () => details.querySelector<HTMLButtonElement>('.details__remove-cover')!;

    confirmAnswer = false;
    remove().click();
    for (let i = 0; i < 4; i++) await settle();
    expect(confirms).toEqual([
      expect.objectContaining({
        title: 'Remove cover?',
        message: expect.stringContaining('Deletes the cover image.'),
        confirmLabel: 'Remove cover',
        destructive: true,
      }),
    ]);
    expect(api.calls('DELETE', `${BASE}/cover`)).toHaveLength(0);

    confirmAnswer = true;
    api.on('GET', BASE, DETAIL);
    remove().click();
    for (let i = 0; i < 6; i++) await settle();
    expect(api.calls('DELETE', `${BASE}/cover`)).toHaveLength(1);
    await details.rendered();
    expect(remove()).toBeNull();
  });

  it('a fresh project offers Read book as the next step and imports then refetches status', async () => {
    const page = await render(
      status({
        hasContent: false,
        volumeIds: [],
        nodes: {},
        items: { total: 0, withAudio: 0, unattributed: 0 },
      }),
    );
    expect(page.querySelector('[aria-current="step"]')?.getAttribute('data-step')).toBe('Import');
    api.on('POST', `${BASE}/import`, undefined).on('GET', `${BASE}/status`, status());

    button(page, 'readBook').click();
    await settle();
    await page.rendered();

    expect(api.calls('POST', `${BASE}/import`).map((r) => r.body)).toEqual([{ reread: false }]);
    expect(api.calls('GET', `${BASE}/status`)).toHaveLength(2);
    expect(text(page.querySelector('[data-step="Import"]'))).toContain('Done');
    expect(toasts).toEqual(['Book read in']);
  });

  const PREVIEW = `${BASE}/attribution/cues/preview`;
  const COUNTS = { unattributed: 3, lines: 5, skippedNoSpeaker: 3, linesWithAudio: 0 };

  it('Attribute… for speakers enqueues every volume with unprocessedOnly, in book order', async () => {
    const page = await render();
    api.on('POST', PREVIEW, COUNTS).on('POST', `${BASE}/attribution/enqueue`, { enqueued: 2 });

    button(page, 'attribute').click();
    await settle();
    expect(attributeDialogTitle()).toBe('Attribute the whole book');
    expect(ensureReady).not.toHaveBeenCalled();
    await answerAttribute('speakers');

    expect(ensureReady).toHaveBeenCalledWith('attribution');
    expect(api.calls('POST', `${BASE}/attribution/enqueue`).map((r) => r.body)).toEqual([
      { level: 'Volume', nodeId: 'v1', unprocessedOnly: true },
      { level: 'Volume', nodeId: 'v2', unprocessedOnly: true },
    ]);
    expect(api.calls('GET', `${BASE}/status`)).toHaveLength(2);
    expect(toasts).toEqual(['Queued 4 paragraphs']);
  });

  it('Attribute… for cues enqueues a cue run on every volume, and counts lines', async () => {
    const page = await render();
    api
      .on('POST', PREVIEW, COUNTS)
      .on('POST', `${BASE}/attribution/cues/enqueue`, { lines: 2, skippedNoSpeaker: 1 });

    button(page, 'attribute').click();
    await answerAttribute('cues');

    expect(ensureReady).toHaveBeenCalledWith('attribution');
    expect(api.calls('POST', `${BASE}/attribution/cues/enqueue`).map((r) => r.body)).toEqual([
      { level: 'Volume', nodeId: 'v1' },
      { level: 'Volume', nodeId: 'v2' },
    ]);
    expect(api.calls('POST', `${BASE}/attribution/enqueue`)).toHaveLength(0);
    expect(toasts).toEqual(['Queued 4 lines']);
  });

  it('the next-step pill opens the same dialog, and Cancel sends nothing', async () => {
    await render(
      status({
        checkpoints: {
          Structure: { state: 'Confirmed', stale: false, at: '2026-10-17T09:00:00Z' },
        },
      }),
    );
    api.on('POST', PREVIEW, COUNTS);
    const { next, runner } = use(ProjectGuide).current()!;
    if (next.kind !== 'act') throw new Error(`the pill is ${next.kind}`);
    expect(next.label).toBe('Next: Speakers · Attribute…');

    void runner.act({ step: next.step, action: next.action });
    await settle();
    expect(attributeDialogTitle()).toBe('Attribute the whole book');
    await answerAttribute(null);
    expect(api.calls('POST', `${BASE}/attribution/enqueue`)).toHaveLength(0);
    expect(runner.busy()).toBeNull();
  });

  it('a failed preview is a toast: no dialog, nothing queued, the button on again', async () => {
    const page = await render();
    api.on('POST', PREVIEW, () => problem(500, 'the book is locked'));
    button(page, 'attribute').click();
    await settle();
    await page.rendered();
    expect(attributeDialogTitle()).toBeNull();
    expect(toasts).toEqual(['problem: the book is locked']);
    expect(ensureReady).not.toHaveBeenCalled();
    expect(isOff(button(page, 'attribute'))).toBe(false);
  });

  it('a nodeStatus delta taking attribution to 0 unassigned leaves Speakers waiting for its review', async () => {
    const page = await render();
    live.seed('dracula');
    const step = (name: string) => page.querySelector<HTMLElement>(`[data-step="${name}"]`)!;
    const chip = (name: string) => text(step(name).querySelector('.r2m-pipeline__chip'));
    expect(step('Structure').getAttribute('aria-current')).toBe('step');
    expect(chip('Speakers')).toContain('3 paragraphs unassigned');

    const attributed = {
      attributionRemaining: 0,
      audioRemaining: 2,
      review: 0,
      attributionProcessing: false,
      attributionQueued: 0,
      isDone: false,
    };
    live.emit('nodeStatus', {
      folder: 'dracula',
      nodes: { v1: attributed, v2: attributed },
      folderAudioRemaining: 4,
    });
    await page.rendered();

    expect(chip('Speakers')).toContain('Review not confirmed');
    expect(blockedWith(button(page, 'attribute'))).toBe(
      'Every line has a speaker and has been asked for a delivery cue',
    );
    expect(step('Structure').getAttribute('aria-current')).toBe('step');
  });

  it('a cancelled preflight queues nothing', async () => {
    const page = await render();
    ensureReady.mockImplementation(async () => false);
    api.on('POST', PREVIEW, COUNTS).on('POST', `${BASE}/attribution/enqueue`, { enqueued: 2 });

    button(page, 'attribute').click();
    await answerAttribute('speakers');

    expect(api.calls('POST', `${BASE}/attribution/enqueue`)).toHaveLength(0);
    expect(toasts).toEqual([]);
  });

  it('Generate needed audio enqueues every volume with needsAudioOnly and the narrator-only policy', async () => {
    const page = await render();
    api.on('POST', `${BASE}/audio/enqueue`, { enqueued: 1 });

    button(page, 'generateAudio').click();
    for (let i = 0; i < 4; i++) await settle();

    expect(ensureReady).toHaveBeenCalledWith('audio');
    expect(api.calls('POST', `${BASE}/audio/enqueue`).map((r) => r.body)).toEqual([
      { level: 'Volume', nodeId: 'v1', needsAudioOnly: true, narratorOnlyMode: true },
      { level: 'Volume', nodeId: 'v2', needsAudioOnly: true, narratorOnlyMode: true },
    ]);
    expect(toasts).toEqual(['Queued 2 items']);
  });

  it('Reread asks for a destructive confirm before posting reread: true', async () => {
    const page = await render();
    api.on('POST', `${BASE}/import`, undefined);

    confirmAnswer = false;
    button(page, 'reread').click();
    for (let i = 0; i < 4; i++) await settle();
    expect(confirms).toEqual([
      expect.objectContaining({ title: 'Reread the book?', destructive: true }),
    ]);
    expect(confirms[0]?.message).not.toContain('confirmed and skipped steps');
    // Built by the Book actions module, the one the Book page uses too (#349).
    expect(confirms).toEqual([rereadAction.confirm({})]);
    expect(api.calls('POST', `${BASE}/import`)).toHaveLength(0);

    confirmAnswer = true;
    button(page, 'reread').click();
    for (let i = 0; i < 4; i++) await settle();
    expect(api.calls('POST', `${BASE}/import`).map((r) => r.body)).toEqual([{ reread: true }]);
    expect(toasts).toEqual(['Book reread']);
  });

  it('Reread names the confirmed and skipped steps it clears when a checkpoint row exists (guidance-primitives 14)', async () => {
    const page = await render(
      status({
        checkpoints: { Structure: { state: 'Confirmed', stale: false, at: '2026-10-18' } },
      }),
    );
    confirmAnswer = false;
    button(page, 'reread').click();
    for (let i = 0; i < 4; i++) await settle();
    expect(confirms[0]?.message).toContain('Clears your confirmed and skipped steps.');
  });

  it('an ordinary book shows no note about scripts (#699)', async () => {
    const page = await render();
    expect(page.querySelector('.script-note')).toBeNull();
    expect(button(page, 'rereadOrdinary')).toBeNull();
    expect(button(page, 'rereadForScripts')).toBeNull();
  });

  it('the Import row says what import found, and links a chapter while the book has it (#699)', async () => {
    const nodes = { ...status().nodes, c1: status().nodes['v1']! };
    const page = await render(status({ nodes }), [], SCRIPT);
    const note = () => page.querySelector('[data-step="Import"] .script-note');
    expect(text(note())).toContain('Found a script in 1 chapter: 5 lines, 1 speaker named');
    note()!.querySelector<HTMLButtonElement>('.script-note__toggle')!.click();
    await page.rendered();
    expect(note()!.querySelector('h4 a')).not.toBeNull();

    api.on('GET', `${BASE}/status`, status({ revision: 2 }));
    await use(ProjectStore, page).refreshStatus();
    await page.rendered();
    expect(note()!.querySelector('h4 a')).toBeNull();
    expect(text(note()!.querySelector('h4'))).toBe('SCENE');
  });

  it.each([
    ['rereadOrdinary', SCRIPT, ordinaryRereadAction, false],
    ['rereadForScripts', { ...DETAIL, detectScripts: false }, scriptRereadAction, true],
  ] as const)(
    '%s confirms, rereads with the setting and reads the detail again (#699)',
    async (action, detail, built, detectScripts) => {
      const page = await render(status(), [], detail);
      api.on('POST', `${BASE}/import`, undefined);

      confirmAnswer = false;
      button(page, action).click();
      for (let i = 0; i < 4; i++) await settle();
      expect(confirms).toEqual([built.confirm({})]);
      expect(api.calls('POST', `${BASE}/import`)).toHaveLength(0);

      confirmAnswer = true;
      api.on('GET', BASE, DETAIL);
      button(page, action).click();
      for (let i = 0; i < 6; i++) await settle();
      await page.rendered();
      expect(api.calls('POST', `${BASE}/import`).map((r) => r.body)).toEqual([
        { reread: true, detectScripts },
      ]);
      expect(button(page, action)).toBeNull();
      expect(toasts).toEqual(['Book reread']);
    },
  );

  it('viewing a History step blocks the script reread like the others (#699)', async () => {
    use(StepView).view('dracula', 's8');
    const page = await render(status(), [], SCRIPT);
    expect(blockedWith(button(page, 'rereadOrdinary'))).toBe(VIEWING_READ_ONLY);
    expect(isOff(page.querySelector<HTMLButtonElement>('.script-note__toggle')!)).toBe(false);
  });

  it('navigation actions route to cast, the Book page (modes and ?action= deep links) and export', async () => {
    // Each navigation leaves the overview, so every action starts from a fresh page.
    const routes: [string, string][] = [
      ['checkStructure', 'projects/dracula/book'],
      ['manualReread', 'projects/dracula/book?action=manual-reread'],
      ['openSpeakers', 'projects/dracula/book?mode=speakers'],
      ['openCast', 'projects/dracula/cast'],
      ['reviewText', 'projects/dracula/book'],
      ['editWithAi', 'projects/dracula/book?action=edit-ai'],
      ['addTitles', 'projects/dracula/book?action=titles'],
      ['openAudioMode', 'projects/dracula/book?mode=audio'],
      ['assemble', 'projects/dracula/export'],
    ];
    for (const [action, expected] of routes) {
      document.body.replaceChildren();
      const page = await render();
      button(page, action).click();
      expect(navigation.calls.at(-1)?.url).toBe(`http://localhost/app/${expected}`);
    }
  });

  it('a checkpoint pill PUTs its state and refetches status; a refusal is a problem toast (guidance-primitives 17)', async () => {
    const page = await render();
    const pill = (step: string, id: string) =>
      page.querySelector<HTMLButtonElement>(`[data-step="${step}"] [data-checkpoint="${id}"]`)!;
    expect(text(page.querySelector('[data-step="Structure"] .r2m-pipeline__checkpoint'))).toBe(
      'Confirm Skip',
    );
    api.on('PUT', `${BASE}/checkpoints/Structure`, undefined).on(
      'GET',
      `${BASE}/status`,
      status({
        checkpoints: { Structure: { state: 'Confirmed', stale: false, at: '2026-10-18' } },
      }),
    );

    pill('Structure', 'confirm').click();
    await settle();
    await page.rendered();

    expect(api.calls('PUT', `${BASE}/checkpoints/Structure`).map((r) => r.body)).toEqual([
      { state: 'Confirmed' },
    ]);
    expect(api.calls('GET', `${BASE}/status`)).toHaveLength(2);
    expect(text(page.querySelector('[data-step="Structure"] .r2m-pipeline__chip'))).toContain(
      'Confirmed',
    );
    expect(text(page.querySelector('[data-step="Structure"] .r2m-pipeline__checkpoint'))).toBe(
      'Reopen',
    );

    api.on('PUT', `${BASE}/checkpoints/Text`, () => problem(422, 'Read the book first'));
    pill('Text', 'skip').click();
    await settle();
    expect(api.calls('PUT', `${BASE}/checkpoints/Text`).map((r) => r.body)).toEqual([
      { state: 'Skipped' },
    ]);
    expect(toasts).toEqual(['problem: Read the book first']);
  });

  it('Add pauses runs in place: the permanent-change confirm with the chapter count, then the command and its toast', async () => {
    const page = await render();
    api.on('GET', `${BASE}/book`, {
      hasContent: true,
      volumes: [],
      characters: [],
      totalParts: 1,
      totalChapters: 3,
    });
    api.on('POST', `${BASE}/commands`, { newEntityId: null });

    confirmAnswer = false;
    button(page, 'addPauses').click();
    for (let i = 0; i < 4; i++) await settle();
    expect(confirms).toEqual([
      expect.objectContaining({
        title: 'Add pauses?',
        message: expect.stringContaining(
          'Inserts a pause between paragraphs and at the end of every chapter (3 chapters).',
        ),
        confirmLabel: 'Add pauses',
        destructive: false,
      }),
    ]);
    expect(api.calls('POST', `${BASE}/commands`)).toHaveLength(0);
    expect(navigation.calls).toHaveLength(0);

    confirmAnswer = true;
    button(page, 'addPauses').click();
    for (let i = 0; i < 4; i++) await settle();
    expect(api.calls('POST', `${BASE}/commands`).map((r) => r.body)).toEqual([
      { type: 'AddPauses' },
    ]);
    expect(api.calls('GET', `${BASE}/status`)).toHaveLength(2);
    expect(toasts).toEqual(['Pauses added']);
  });

  it('the Titles row carries its advice line while Structure is unsettled', async () => {
    const page = await render();
    expect(text(page.querySelector('[data-step="Titles"] .r2m-advice'))).toBe(
      'Usually done after Structure: a reread drops inserted titles.',
    );
    expect(page.querySelector('[data-step="Import"] .r2m-advice')).toBeNull();
  });

  it('? opens one step’s help in both placements, toggles it off, and switches to another step', async () => {
    const page = await render();
    const toggle = (step: string) =>
      page.querySelector<HTMLButtonElement>(`[data-step="${step}"] .r2m-pipeline__help-toggle`)!;
    const open = () =>
      [...page.querySelectorAll<HTMLElement>('.overview__help')].map(
        (h) =>
          `${h.classList.contains('overview__help--side') ? 'side' : 'inline'}:${h.querySelector('.r2m-help')?.getAttribute('data-step')}`,
      );
    expect(open()).toEqual([]);
    expect(
      page.querySelector('.overview__body')?.classList.contains('overview__body--help-open'),
    ).toBe(false);

    toggle('Structure').click();
    await page.rendered();
    expect(open().sort()).toEqual(['inline:Structure', 'side:Structure']);
    expect(
      page.querySelector('.overview__body')?.classList.contains('overview__body--help-open'),
    ).toBe(true);
    expect(
      page
        .querySelector('[data-step="Structure"]')
        ?.classList.contains('r2m-pipeline__step--help-open'),
    ).toBe(true);
    expect(page.querySelector('.overview__details .overview__help--side')).not.toBeNull();
    expect(
      page.querySelector(
        '[data-step="Structure"] .r2m-pipeline__help-inline .overview__help--inline',
      ),
    ).not.toBeNull();
    // The details card is still in the document (CSS hides it at laptop width).
    expect(page.querySelector('r2m-project-details-panel')).not.toBeNull();

    toggle('Speakers').click();
    await page.rendered();
    expect(open().sort()).toEqual(['inline:Speakers', 'side:Speakers']);

    toggle('Speakers').click();
    await page.rendered();
    expect(open()).toEqual([]);

    toggle('Export').click();
    await page.rendered();
    page
      .querySelector<HTMLButtonElement>('.overview__help--side [aria-label="Close help"]')!
      .click();
    await page.rendered();
    expect(open()).toEqual([]);
    expect(
      page.querySelector('.overview__body')?.classList.contains('overview__body--help-open'),
    ).toBe(false);
  });

  it('editing the title inline PATCHes and shows the returned detail', async () => {
    const page = await render();
    api.on('PATCH', BASE, { ...DETAIL, title: "Dracula's Guest" });
    const edit = page.querySelector<HTMLButtonElement>(
      '.details__title .r2m-inline-edit__display',
    )!;
    edit.click();
    await page.rendered();
    const input = page.querySelector<HTMLInputElement>('.details__title input')!;
    input.value = "Dracula's Guest";
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    await settle();
    await page.rendered();

    expect(api.calls('PATCH', BASE).map((r) => r.body)).toEqual([{ title: "Dracula's Guest" }]);
    expect(page.querySelector('.r2m-page-header__title')?.textContent).toBe("Dracula's Guest");
  });

  it('the narrator-only switch PUTs the policy and refetches the detail', async () => {
    const page = await render();
    api.on('PUT', `${BASE}/narrator-only-mode`, undefined);
    const toggle = page.querySelector<HTMLInputElement>('input[name=narratorOnly]')!;
    toggle.checked = false;
    toggle.dispatchEvent(new Event('change'));
    await settle();

    expect(api.calls('PUT', `${BASE}/narrator-only-mode`).map((r) => r.body)).toEqual([
      { enabled: false },
    ]);
    expect(api.calls('GET', BASE)).toHaveLength(2);
  });

  it('a refused narrator-only toggle snaps back to what the host holds', async () => {
    const page = await render();
    api.on('PUT', `${BASE}/narrator-only-mode`, () => problem(409, 'policy locked'));
    const toggle = page.querySelector<HTMLInputElement>('input[name=narratorOnly]')!;
    toggle.checked = false;
    toggle.dispatchEvent(new Event('change'));
    await settle();
    await page.rendered();

    expect(toasts).toEqual(['problem: policy locked']);
    expect(api.calls('GET', BASE)).toHaveLength(2);
    expect(page.querySelector<HTMLInputElement>('input[name=narratorOnly]')?.checked).toBe(true);
  });

  it('shows the newest build on the export step', async () => {
    const page = await render(status(), [
      {
        fileName: 'dracula.m4b',
        sizeBytes: 1,
        createdAt: '2026-09-19T10:00:00Z',
        isPartial: false,
      },
    ]);
    const exportStep = page.querySelector('[data-step="Export"]')!;
    expect(text(exportStep)).toContain(`Last build: ${formatBuildDate('2026-09-19T10:00:00Z')}`);
    expect(exportStep.classList.contains('r2m-pipeline__step--done')).toBe(true);
  });
});
