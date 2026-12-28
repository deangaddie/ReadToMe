import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import { ActivityStore } from '@app/activity/activity-store';
import { LlmStreamFeed } from '@app/activity/stream-feed';
import {
  type CharacterSummaryDto,
  type ProjectDetailDto,
  type ProjectStatusDto,
  StepView,
  VIEWING_READ_ONLY,
} from '@app/api';
import { Router, type RouteDef } from '@app/core/router';
import { override, resetServices, use } from '@app/core/services';
import { signal } from '@app/core/signals';
import { Preflight } from '@app/shared/preflight';
import { ToastService } from '@app/ui/toast';
import { FakeApi } from '../../../testing/fake-api';
import { IDLE_VOICE_BATCH } from '@app/live/live-state';
import { FakeLive } from '../../../testing/fake-live';
import { type FakeNavigation, installNavigation, settle } from '../../../testing/fake-navigation';
import type { CastPage } from './cast-page';
import '../project/project-shell';
import './cast-page';
import { blockedWith } from '../../../testing/description';

const BASE = '/api/projects/dracula';
const SUMMARY = `${BASE}/characters/summary`;
const COMMANDS = `${BASE}/commands`;

function detail(linked = false): ProjectDetailDto {
  return {
    folderName: 'dracula',
    title: 'Dracula',
    bookTitle: 'Dracula',
    author: 'Bram Stoker',
    filename: 'dracula.epub',
    fileType: 'Epub',
    coverImage: null,
    narratorOnlyMode: false,
    scriptFound: null,
    detectScripts: true,
    series: null,
    narrator: linked
      ? { characterId: 'arthur', displayName: 'Arthur', isLinked: true }
      : { characterId: 'narrator', displayName: 'Narrator', isLinked: false },
  };
}

const STATUS: ProjectStatusDto = {
  hasContent: true,
  characters: 3,
  charactersWithLines: 2,
  readyVoices: 1,
  items: { total: 8, withAudio: 2, unattributed: 3 },
  attribution: { remaining: 3, processing: false, queued: 0 },
  waitingCues: { lines: 0, scriptLines: 0 },
  audio: { remaining: 4 },
  review: 0,
  volumeIds: ['v1'],
  nodes: {},
  pauseParagraphs: 0,
  checkpoints: {},
  revision: 1,
};

function row(name: string, overrides: Partial<CharacterSummaryDto> = {}): CharacterSummaryDto {
  return {
    id: name.toLowerCase(),
    name,
    aliases: [],
    lineCount: 0,
    voiceCount: 0,
    readyVoiceCount: 0,
    isNarrator: name === 'Narrator',
    narratesBook: false,
    seriesLink: null,
    ...overrides,
  };
}

const ROWS = [
  row('Narrator'),
  row('Mina', { lineCount: 9 }),
  row('Arthur', {
    lineCount: 5,
    voiceCount: 2,
    readyVoiceCount: 1,
    aliases: [{ id: 'a', name: 'Godalming' }],
  }),
];

const ROUTES: RouteDef[] = [
  {
    path: 'projects/:folder',
    tag: 'r2m-project-shell',
    children: [
      { path: 'cast', tag: 'r2m-cast-page' },
      { path: 'cast/:characterId', tag: 'r2m-cast-page' },
    ],
  },
];

let api: FakeApi;
let navigation: FakeNavigation;
let toasts: string[];
let liveFake: FakeLive;
let preflightTasks: string[];
let preflightAnswer: boolean;
let drawerOpen: ReturnType<typeof signal<boolean>>;

beforeEach(() => {
  resetServices();
  api = new FakeApi();
  api.install();
  liveFake = new FakeLive().install();
  toasts = [];
  override(ToastService, {
    success: (m: string) => toasts.push(m),
    problem: (p: { detail?: string }) => toasts.push(`problem: ${p.detail}`),
  } as unknown as ToastService);
  preflightTasks = [];
  preflightAnswer = true;
  override(Preflight, {
    ensureReady: async (task: string) => {
      preflightTasks.push(task);
      return preflightAnswer;
    },
  } as unknown as Preflight);
  drawerOpen = signal(false);
  override(ActivityStore, { drawerOpen } as unknown as ActivityStore);
  override(LlmStreamFeed, {
    acquire: () => undefined,
    release: () => undefined,
    events: signal([]),
    maxUnits: 50,
  } as unknown as LlmStreamFeed);
});
afterEach(() => document.body.replaceChildren());

/** The cast page under the project shell, through a root outlet as in the app. */
async function render(
  path = 'projects/dracula/cast',
  rows = ROWS,
  linked = false,
  voiceNames: Record<string, string[]> = {},
) {
  api.on('GET', BASE, detail(linked)).on('GET', `${BASE}/status`, STATUS);
  api.on('GET', SUMMARY, rows);
  for (const r of rows) {
    api.on('GET', `${BASE}/characters/${r.id}/lines`, []);
    api.on('GET', `${BASE}/characters/${r.id}/voices`, {
      defaultVoiceId: null,
      voices: (voiceNames[r.id] ?? []).map((name) => ({ name })),
    });
    api.on('GET', `${BASE}/characters/${r.id}/voice-rules`, []);
    api.on('GET', `${BASE}/characters/${r.id}/voice-rules/preview`, []);
  }
  navigation = installNavigation(path);
  const router = new Router();
  override(Router, router);
  router.start(ROUTES, async () => true);
  const outlet = document.createElement('r2m-outlet');
  document.body.append(outlet);
  for (let i = 0; i < 4; i++) await settle();
  const page = outlet.querySelector<CastPage>('r2m-cast-page');
  if (!page) throw new Error('the cast page did not render');
  await page.rendered();
  await page.rendered();
  return { page, router };
}

const names = (page: Element) =>
  Array.from(page.querySelectorAll('.cast__name')).map((n) => n.textContent?.trim());
const text = (el: Element | null) => el?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

describe('r2m-cast-page', () => {
  it('lists the roster with the Narrator first, alias counts and readiness chips', async () => {
    const { page } = await render();
    expect(page.querySelector('.r2m-page-header__subtitle')?.textContent).toBe('Dracula');
    expect(names(page)).toEqual(['Narrator', 'Arthur', 'Mina']);
    const arthur = page.querySelector('.cast__row[data-character-id="arthur"]')!;
    expect(arthur.getAttribute('href')).toBe('projects/dracula/cast/arthur');
    expect(arthur.querySelector('.cast__aliases')?.textContent).toBe('1');
    expect(arthur.querySelector('.cast__aliases')?.getAttribute('data-tooltip')).toBe('Godalming');
    expect(text(arthur.querySelector('.r2m-status-chip'))).toContain('1 / 2');
    expect(
      page.querySelector('.cast__row[data-character-id="narrator"] .cast__icon--book'),
    ).not.toBeNull();
    expect(text(page.querySelector('.cast__detail'))).toContain('Select a character');
    expect(page.querySelector('r2m-narrator-banner')?.textContent).toContain('Say who tells it');
  });

  it('a series-linked row carries the link badge, and a differs badge when its Voices differ (#222)', async () => {
    const link = (differs: boolean) => ({
      seriesId: 'h',
      seriesCharacterId: `sc-${differs}`,
      seriesName: 'Sherlock Holmes',
      bookCount: 3,
      differs,
    });
    const { page } = await render('projects/dracula/cast', [
      row('Narrator'),
      row('Mina', { seriesLink: link(false) }),
      row('Arthur', { seriesLink: link(true) }),
    ]);
    const badges = (id: string) => {
      const r = page.querySelector(`.cast__row[data-character-id="${id}"]`)!;
      return [
        r.querySelector('[data-testid=series-badge]'),
        r.querySelector('[data-testid=differs-badge]'),
      ];
    };
    expect(badges('narrator')).toEqual([null, null]);
    const [minaLink, minaDiffers] = badges('mina');
    expect(minaLink?.querySelector('[role=img]')?.getAttribute('aria-label')).toBe(
      'Linked in Sherlock Holmes',
    );
    expect(minaDiffers).toBeNull();
    const [, arthurDiffers] = badges('arthur');
    expect(arthurDiffers?.querySelector('[role=img]')?.getAttribute('aria-label')).toBe(
      'Differs from series',
    );
    expect(arthurDiffers?.getAttribute('data-tooltip')).toBe(
      'Differs from series: its Voices here are not the copy the other books in Sherlock Holmes hold',
    );
  });

  it('the search and sort sit in one named search landmark', async () => {
    const { page } = await render();
    const landmark = page.querySelector('search[aria-label="Filter characters"]');
    expect(landmark?.querySelector('input[type=search]')).not.toBeNull();
    expect(landmark?.querySelector('.cast__sort select')).not.toBeNull();
    expect(page.querySelectorAll('search').length).toBe(1);
  });

  it('search filters by name or alias and sort reorders', async () => {
    const { page } = await render();
    const search = page.querySelector<HTMLInputElement>('input[type=search]')!;
    search.value = 'godalming';
    search.dispatchEvent(new Event('input'));
    await page.rendered();
    expect(names(page)).toEqual(['Arthur']);
    search.value = 'zzz';
    search.dispatchEvent(new Event('input'));
    await page.rendered();
    expect(text(page.querySelector('.cast__none'))).toBe('No character matches "zzz".');
    search.value = '';
    search.dispatchEvent(new Event('input'));
    const sort = page.querySelector<HTMLSelectElement>('.cast__sort select')!;
    sort.value = 'lines';
    sort.dispatchEvent(new Event('change'));
    await page.rendered();
    expect(names(page)).toEqual(['Narrator', 'Mina', 'Arthur']);
    sort.value = 'readiness';
    sort.dispatchEvent(new Event('change'));
    await page.rendered();
    expect(names(page)).toEqual(['Narrator', 'Arthur', 'Mina']);
  });

  it('changing the sort announces the result once, counting the rows the search leaves', async () => {
    const said: string[] = [];
    // happy-dom has no ariaNotify: record what the announcer says on the document.
    document.ariaNotify = (text: string) => void said.push(text);
    try {
      const { page } = await render();
      const search = page.querySelector<HTMLInputElement>('input[type=search]')!;
      search.value = 'a';
      search.dispatchEvent(new Event('input'));
      await page.rendered();
      expect(said).toEqual([]);
      const sort = page.querySelector<HTMLSelectElement>('.cast__sort select')!;
      sort.value = 'lines';
      sort.dispatchEvent(new Event('change'));
      await page.rendered();
      expect(names(page)).toEqual(['Narrator', 'Mina', 'Arthur']);
      expect(said).toEqual(['Sorted by lines, 3 characters']);
      search.value = 'godalming';
      search.dispatchEvent(new Event('input'));
      sort.value = 'name';
      sort.dispatchEvent(new Event('change'));
      await page.rendered();
      expect(said).toEqual(['Sorted by lines, 3 characters', 'Sorted by name, 1 character']);
    } finally {
      delete document.ariaNotify;
    }
  });

  it('the route selects the character and marks its row', async () => {
    const { page } = await render('projects/dracula/cast/arthur');
    expect(page.querySelector('.cast--detail')).not.toBeNull();
    expect(page.querySelector('.cast__row--selected')?.getAttribute('data-character-id')).toBe(
      'arthur',
    );
    expect(page.querySelector('.cast__row--selected')?.getAttribute('aria-current')).toBe('page');
    const detailEl = page.querySelector('r2m-character-detail')!;
    await detailEl.rendered();
    expect(detailEl.textContent).toContain('Arthur');
    expect(api.calls('GET', `${BASE}/characters/arthur/lines`)).toHaveLength(1);
  });

  it('an unknown id says the character was not found and links back', async () => {
    const { page } = await render('projects/dracula/cast/ghost');
    api.on('GET', `${BASE}/characters/ghost/lines`, []);
    await settle();
    await page.rendered();
    expect(text(page.querySelector('.cast__detail'))).toContain('Character not found');
    expect(page.querySelector('.cast__detail a')?.getAttribute('href')).toBe(
      'projects/dracula/cast',
    );
  });

  it('an empty roster shows the empty state', async () => {
    const { page } = await render('projects/dracula/cast', []);
    expect(text(page.querySelector('.cast__list'))).toContain('No characters yet');
  });

  it('Add character prompts for a name, posts CreateCharacter and opens the new one', async () => {
    const { page } = await render();
    api.on('POST', COMMANDS, { outcome: 'Committed', newEntityId: 'van-helsing' });
    page.querySelector<HTMLButtonElement>('[data-action="add-character"]')!.click();
    await settle();
    const prompt = document.querySelector('r2m-text-prompt-dialog')!;
    await prompt.rendered();
    const input = prompt.querySelector<HTMLInputElement>('.r2m-text-prompt-dialog__input')!;
    input.value = 'Van Helsing';
    input.dispatchEvent(new Event('input'));
    await prompt.rendered();
    prompt.querySelector<HTMLButtonElement>('.r2m-text-prompt-dialog__confirm')!.click();
    await settle();
    await settle();
    expect(api.calls('POST', COMMANDS).map((r) => r.body)).toEqual([
      { type: 'CreateCharacter', name: 'Van Helsing' },
    ]);
    expect(navigation.calls.at(-1)?.url).toBe(
      'http://localhost/app/projects/dracula/cast/van-helsing',
    );
  });

  it('the toolbar is off while a voice batch runs', async () => {
    const { page } = await render();
    const actions = ['discover', 'generate-prompts', 'generate-audio', 'add-character'];
    const disabled = () =>
      actions.map((a) => page.querySelector<HTMLButtonElement>(`[data-action="${a}"]`)!.disabled);
    expect(disabled()).toEqual([false, false, false, false]);
    liveFake.voiceBatch.set({ ...IDLE_VOICE_BATCH, isRunning: true });
    await page.rendered();
    expect(disabled()).toEqual([true, true, true, true]);
  });

  it('viewing a History step, the toolbar and the narrator banner are off with the reason; rows still select (ticket 32)', async () => {
    use(StepView).view('dracula', 's8');
    const { page } = await render('projects/dracula/cast/arthur');
    for (const action of ['discover', 'generate-prompts', 'generate-audio', 'add-character']) {
      const control = page.querySelector<HTMLButtonElement>(`[data-action="${action}"]`)!;
      expect(blockedWith(control)).toBe(VIEWING_READ_ONLY);
    }
    const picker = page.querySelector<HTMLSelectElement>('r2m-narrator-banner select')!;
    expect(blockedWith(picker)).toBe(VIEWING_READ_ONLY);
    expect(page.querySelector('r2m-character-detail')).not.toBeNull();
    expect(page.querySelector('.cast__search, input[type=search]')).not.toBeNull();
  });

  it('Discover is gated by preflight and opens the discovery dialog over the roster', async () => {
    const { page } = await render();
    preflightAnswer = false;
    page.querySelector<HTMLButtonElement>('[data-action="discover"]')!.click();
    await settle();
    expect(preflightTasks).toEqual(['discovery']);
    expect(document.querySelector('r2m-discovery-dialog')).toBeNull();

    preflightAnswer = true;
    api.on('POST', `${BASE}/characters/discover`, {
      status: 'Ok',
      reason: null,
      characters: [{ name: 'Van Helsing', aliases: [], existingCharacterId: null }],
      collisions: [],
    });
    api.on('POST', `${BASE}/characters/discover/apply`, { applied: 1 });
    page.querySelector<HTMLButtonElement>('[data-action="discover"]')!.click();
    await settle();
    const dialog = document.querySelector('r2m-discovery-dialog')!;
    expect(dialog.data.roster.map((r) => r.name)).toEqual(['Narrator', 'Mina', 'Arthur']);
    await settle();
    await dialog.rendered();
    api.on('GET', SUMMARY, [...ROWS, row('Van Helsing')]);
    dialog.querySelector<HTMLButtonElement>('[data-action="apply"]')!.click();
    await settle();
    await settle();
    await page.rendered();
    expect(toasts).toEqual(['1 character added']);
    expect(names(page)).toContain('Van Helsing');
  });

  it('?discover=1 opens discovery once the roster is up and drops the param', async () => {
    api.on('POST', `${BASE}/characters/discover`, () => new Promise(() => undefined));
    const { page } = await render('projects/dracula/cast?discover=1');
    await settle();
    expect(preflightTasks).toEqual(['discovery']);
    expect(document.querySelector('r2m-discovery-dialog')).not.toBeNull();
    const last = navigation.calls.at(-1)!;
    expect(last.url).toBe('http://localhost/app/projects/dracula/cast');
    expect(last.history).toBe('replace');
    expect(page.isConnected).toBe(true);
  });

  it('Generate voice prompts starts the batch at once without voices and opens the drawer', async () => {
    const { page } = await render('projects/dracula/cast', [row('Narrator'), row('Mina')]);
    api.on('POST', `${BASE}/voice-batch/prompts`, { started: true });
    page.querySelector<HTMLButtonElement>('[data-action="generate-prompts"]')!.click();
    await settle();
    await settle();
    expect(document.querySelector('r2m-voice-scope-dialog')).toBeNull();
    expect(preflightTasks).toEqual(['voicePrompt']);
    expect(api.calls('POST', `${BASE}/voice-batch/prompts`).map((r) => r.body)).toEqual([
      { regenerateAll: false },
    ]);
    expect(drawerOpen()).toBe(true);
  });

  it('with voices the scope dialog comes first; Cancel starts nothing', async () => {
    const { page } = await render();
    page.querySelector<HTMLButtonElement>('[data-action="generate-prompts"]')!.click();
    await settle();
    const scope = document.querySelector('r2m-voice-scope-dialog')!;
    await scope.rendered();
    Array.from(scope.querySelectorAll('button'))
      .find((b) => b.textContent?.trim() === 'Cancel')!
      .click();
    await settle();
    expect(preflightTasks).toEqual([]);
    expect(api.calls('POST', `${BASE}/voice-batch/prompts`)).toHaveLength(0);
  });

  it('Generate audio is gated by preflight and toasts a refused start', async () => {
    const { page } = await render();
    api.on('POST', `${BASE}/voice-batch/audio`, () =>
      Response.json(
        { title: 'Conflict', status: 409, detail: 'A batch is running' },
        { status: 409 },
      ),
    );
    page.querySelector<HTMLButtonElement>('[data-action="generate-audio"]')!.click();
    await settle();
    await settle();
    expect(preflightTasks).toEqual(['voiceDesign']);
    expect(toasts).toEqual(['problem: A batch is running']);
    expect(drawerOpen()).toBe(false);
  });

  it('the banner links a narrator through SetNarratorCharacter', async () => {
    const { page } = await render();
    api.on('POST', COMMANDS, { outcome: 'Committed' });
    const banner = page.querySelector('r2m-narrator-banner')!;
    banner.pick('arthur');
    await settle();
    expect(api.calls('POST', COMMANDS).map((r) => r.body)).toEqual([
      { type: 'SetNarratorCharacter', characterId: 'arthur' },
    ]);
  });

  it('a linked narrator names the seed row and shows the signpost in its place', async () => {
    const linkedRows = [row('Narrator'), row('Mina'), row('Arthur', { narratesBook: true })];
    const { page } = await render('projects/dracula/cast/narrator', linkedRows, true, {
      narrator: ['Narrator Voice'],
    });
    await settle();
    await page.rendered();
    expect(names(page)).toEqual(['Narrator → Arthur', 'Arthur', 'Mina']);
    const signpost = page.querySelector('[data-testid="narrator-signpost"]')!;
    expect(text(signpost)).toContain('Narrator → Arthur');
    expect(text(signpost)).toContain('1 unused narrator voice');
    expect(text(signpost)).toContain('Narrator Voice');
    expect(page.querySelector('r2m-character-detail')).toBeNull();

    Array.from(signpost.querySelectorAll('button'))
      .find((b) => b.textContent?.includes('Go to Arthur'))!
      .click();
    expect(navigation.calls.at(-1)?.url).toBe('http://localhost/app/projects/dracula/cast/arthur');
  });

  it('a failed roster load shows the error chip', async () => {
    api.on('GET', BASE, detail()).on('GET', `${BASE}/status`, STATUS);
    api.on('GET', SUMMARY, () =>
      Response.json({ title: 'Error', status: 500, detail: 'db locked' }, { status: 500 }),
    );
    navigation = installNavigation('projects/dracula/cast');
    const router = new Router();
    override(Router, router);
    router.start(ROUTES, async () => true);
    const outlet = document.createElement('r2m-outlet');
    document.body.append(outlet);
    for (let i = 0; i < 4; i++) await settle();
    const page = outlet.querySelector<CastPage>('r2m-cast-page')!;
    await page.rendered();
    await page.rendered();
    expect(text(page.querySelector('.r2m-status-chip--error'))).toContain(
      'Cast could not be loaded: db locked',
    );
  });
});
