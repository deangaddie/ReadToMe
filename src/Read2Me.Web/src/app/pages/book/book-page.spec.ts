import type { QueueMessage } from '@app/api';
import { afterEach, beforeEach, describe, expect, it, mock, spyOn } from 'bun:test';
import {
  type BookOverviewDto,
  type ParagraphDto,
  type ProjectStatusDto,
  type PronunciationSpanReport,
  STALE_READ_ONLY,
  StepView,
  VIEWING_READ_ONLY,
} from '@app/api';
import { Router, type RouteDef } from '@app/core/router';
import { override, resetServices, use } from '@app/core/services';
import type { Receipt } from '@app/live/live-messages';
import { REFETCH_DEBOUNCE_MS } from '@app/shared/debounced';
import { Preflight } from '@app/shared/preflight';
import { type ConfirmOptions, ConfirmService, PromptService } from '@app/ui/dialogs';
import { ToastService } from '@app/ui/toast';
import { STRUCTURE_RULES } from '../../../testing/structure-rules';
import { answerAttribute, attributeDialogTitle } from '../../../testing/attribute-dialog';
import { FakeApi, problem } from '../../../testing/fake-api';
import { FakeLive } from '../../../testing/fake-live';
import { type FakeNavigation, installNavigation, settle } from '../../../testing/fake-navigation';
import { ordinaryRereadAction, rereadAction } from './book-actions';
import { BookEditor } from './book-editor';
import { BookStore } from './book-store';
import { type BookPage, UNKNOWN_CHAPTER_MESSAGE } from './book-page';
import { AudioSelectionStore, SelectionStore } from './selection-store';
import { SelectionWorkflow } from './selection-workflow';
import { SpeakerAssigner } from './speaker-assigner';
import '../project/project-shell';
import './book-page';
import { ownText } from '../../../testing/own-text';
import { blockedWith, isOff } from '../../../testing/description';

const BASE = '/api/projects/dracula';

const OVERVIEW: BookOverviewDto = {
  hasContent: true,
  volumes: [{ id: 'v1', title: null }],
  characters: [{ id: 'h', name: 'Elizabeth', aliases: [] }],
  totalParts: 1,
  totalChapters: 2,
  revision: 1,
  structureRules: STRUCTURE_RULES,
};

/** A read-in book with every derived Pipeline condition held and no checkpoint rows. */
const STATUS: ProjectStatusDto = {
  hasContent: true,
  characters: 1,
  charactersWithLines: 1,
  readyVoices: 1,
  items: { total: 3, withAudio: 0, unattributed: 0 },
  attribution: { remaining: 0, processing: false, queued: 0 },
  waitingCues: { lines: 0, scriptLines: 0 },
  audio: { remaining: 0 },
  review: 0,
  volumeIds: ['v1'],
  nodes: {},
  pauseParagraphs: 0,
  checkpoints: {},
  revision: 1,
};

/** What the Attribute… dialog reads before it opens. */
const CUE_PREVIEW = { unattributed: 3, lines: 0, skippedNoSpeaker: 3, linesWithAudio: 0 };

const DIALOG = (id: string): ParagraphDto => ({
  id,
  isPauseParagraph: false,
  items: [
    {
      id: `${id}-i`,
      itemType: 'Character',
      text: `"${id}"`,
      characterId: null,
      audioFileName: null,
      voiceInstructions: null,
      scriptLabel: null,
      speakerProtected: false,
      cueProtected: false,
      cueAsked: false,
      orderKey: 'a',
      isPause: false,
    },
  ],
});

const ROUTES: RouteDef[] = [
  {
    path: 'projects/:folder',
    tag: 'r2m-project-shell',
    children: [{ path: 'book', tag: 'r2m-book-page' }],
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

/** The book page under the project shell, through a root outlet as in the app. */
async function start(path: string) {
  navigation = installNavigation(path);
  const router = new Router();
  override(Router, router);
  router.start(ROUTES, async () => true);
  const outlet = document.createElement('r2m-outlet');
  document.body.append(outlet);
  for (let i = 0; i < 4; i++) await settle();
  const page = outlet.querySelector<BookPage>('r2m-book-page');
  if (!page) throw new Error('the book page did not render');
  await page.rendered();
  return { page, store: use(BookStore, page), router };
}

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
    info: (m: string) => toasts.push(m),
    warn: (m: string) => toasts.push(m),
    error: (m: string) => toasts.push(m),
    problem: (p: { detail?: string }) => toasts.push(`problem: ${p.detail}`),
  } as unknown as ToastService);
  api
    .on('GET', BASE, {
      folderName: 'dracula',
      title: 'Dracula',
      narrator: null,
      narratorOnlyMode: false,
    })
    .on('GET', `${BASE}/status`, STATUS)
    .on('GET', `${BASE}/book`, OVERVIEW)
    .on('GET', `${BASE}/audio/reviews`, {})
    .on('GET', `${BASE}/nodes/Volume/v1/children`, { parts: [{ id: 'p1', title: null }] })
    .on('GET', `${BASE}/nodes/Part/p1/children`, {
      chapters: [
        { id: 'c1', title: 'Jonathan Harker’s Journal' },
        { id: 'c2', title: null },
      ],
    })
    .on('GET', `${BASE}/nodes/Chapter/c1/children`, { paragraphs: [DIALOG('p1'), DIALOG('p2')] })
    .on('GET', `${BASE}/nodes/Chapter/c2/children`, { paragraphs: [DIALOG('p3')] })
    .on('GET', `${BASE}/nodes/Chapter/c1/voices`, {})
    .on('GET', `${BASE}/nodes/Chapter/c2/voices`, {});
});
afterEach(() => document.body.replaceChildren());

const text = (el: Element | null) => el?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

/** Opens a Node menu from its trigger and lists the entries it offers. */
async function menuEntries(page: BookPage, trigger: HTMLButtonElement) {
  trigger.click();
  await page.rendered();
  const entries = Array.from(page.querySelectorAll<HTMLElement>('[role="menu"] [data-entry]'));
  return entries.map((e) => e.dataset['entry']);
}

/**
 * Answers each command with `respond` and echoes an accepted one as this tab's own receipt, so
 * the editor moves to the next command without waiting out its timeout.
 */
function echoOwnReceipts(respond: (body: unknown) => unknown) {
  const listeners: ((r: Receipt) => void)[] = [];
  (live as unknown as { receipts: unknown }).receipts = (
    _folder: string,
    listener: (r: Receipt) => void,
  ) => (listeners.push(listener), () => undefined);
  let revision = 1;
  api.on('POST', `${BASE}/commands`, (body) => {
    const reply = respond(body);
    if (reply instanceof Response) return reply;
    revision++;
    for (const listener of listeners) {
      listener({
        folder: 'dracula',
        mutationName: (body as { type: string }).type,
        mutationId: `m${revision}`,
        revision,
        originId: 'fake-connection',
        isOwn: true,
        effects: {
          scope: 'Exact',
          createdId: null,
          createdParentId: null,
          facets: ['Structure'],
          nodeIds: [],
          paragraphIds: [],
          paragraphItemIds: [],
          structural: [],
          changedNothing: false,
        },
      });
    }
    return reply;
  });
}
describe('r2m-book-page', () => {
  it('shows an empty state when the book has not been read in', async () => {
    api.on('GET', `${BASE}/book`, { ...OVERVIEW, hasContent: false, volumes: [] });
    const { page } = await start('projects/dracula/book');
    expect(page.textContent).toContain('The book has not been read in yet');
    expect(page.querySelector('r2m-measured-list')).toBeNull();
    expect(page.querySelector('a.r2m-button')?.getAttribute('href')).toBe('./');
  });

  it('opens the first chapter and renders its header and paragraph rows in the list', async () => {
    const { page, store } = await start('projects/dracula/book');
    // happy-dom gives the list no height, so the edge check (as in a real short viewport) has
    // already asked for the next chapter: the window starts with c1 and may hold c2 too.
    expect(store.window()[0]).toBe('c1');
    expect(text(page.querySelector('.book__chapter'))).toBe('Jonathan Harker’s Journal');
    const rows = page.querySelectorAll('.r2m-vlist__row');
    expect(Array.from(rows, (r) => r.getAttribute('data-row-key')).slice(0, 3)).toEqual([
      'chapter:c1',
      'paragraph:p1',
      'paragraph:p2',
    ]);
    expect(page.querySelectorAll('.r2m-paragraph[data-chapter-id=c1]').length).toBe(2);
    expect(page.querySelector('.book__skeleton')).toBeNull();
    // The current chapter follows the list's top row.
    expect(page.getAttribute('data-current-chapter')).toBe('c1');
  });

  it('a chapter that begins a Volume or Part the tree shows has their headings above it', async () => {
    api
      .on('GET', `${BASE}/book`, {
        ...OVERVIEW,
        volumes: [
          { id: 'v1', title: 'Book One' },
          { id: 'v2', title: null },
        ],
      })
      .on('GET', `${BASE}/nodes/Volume/v1/children`, {
        parts: [
          { id: 'p1', title: 'Arrival' },
          { id: 'p2', title: null },
        ],
      })
      .on('GET', `${BASE}/nodes/Part/p1/children`, { chapters: [{ id: 'c1', title: 'One' }] })
      .on('GET', `${BASE}/nodes/Part/p2/children`, { chapters: [{ id: 'c2', title: 'Two' }] });
    const { page, store } = await start('projects/dracula/book');
    await store.openChapter('c2');
    await store.loadPrevious(false);
    await page.rendered();

    const keys = Array.from(page.querySelectorAll('.r2m-vlist__row'), (r) =>
      r.getAttribute('data-row-key'),
    ).filter((k) => !k?.startsWith('paragraph:'));
    expect(keys).toEqual(['volume:v1', 'part:p1', 'chapter:c1', 'part:p2', 'chapter:c2']);
    const heading = (id: string) => {
      const el = page.querySelector(`.book__heading[data-node-id=${id}] h2`);
      return [el?.className.match(/book__(volume|part)/)?.[1], text(el)];
    };
    expect(heading('v1')).toEqual(['volume', 'Book One']);
    expect(heading('p1')).toEqual(['part', 'Arrival']);
    expect(heading('p2')).toEqual(['part', 'Untitled part 2']);
    const placeholder = (id: string) =>
      page
        .querySelector(`.book__heading[data-node-id=${id}] h2`)
        ?.classList.contains('r2m-placeholder-title');
    expect([placeholder('v1'), placeholder('p1'), placeholder('p2')]).toEqual([false, false, true]);
    // Opening a chapter still makes the chapter current, not the heading above it.
    expect(store.currentChapterId()).toBe('c2');
  });

  it('a single volume with a single part shows no Volume or Part heading', async () => {
    const { page } = await start('projects/dracula/book');
    expect(page.querySelector('.book__volume, .book__part')).toBeNull();
  });

  it('lists the chapters in the tree with their badges, and a tree click opens a chapter', async () => {
    api.on('GET', `${BASE}/status`, {
      ...STATUS,
      nodes: {
        c1: {
          attributionRemaining: 3,
          audioRemaining: 0,
          review: 0,
          attributionProcessing: false,
          attributionQueued: 0,
          isDone: false,
        },
      },
      audio: { remaining: 0 },
    });
    const { page, store } = await start('projects/dracula/book');
    const tree = page.querySelector('nav.book__tree r2m-structure-tree')!;
    const titles = () =>
      Array.from(tree.querySelectorAll('.tree__title')).map((n) => n.textContent?.trim());
    expect(titles()).toEqual(['Jonathan Harker’s Journal', 'Untitled chapter 2']);
    expect(tree.querySelector('[data-node-id=c1] .r2m-count-badge')?.textContent).toContain('3');
    expect(tree.querySelector('[data-node-id=c1]')?.getAttribute('aria-current')).toBe('true');
    expect(store.window()[0]).toBe('c1');
    // One shared menu element serves every trigger on the page.
    expect(page.querySelectorAll('r2m-node-menu').length).toBe(1);
    expect(tree.querySelectorAll('.r2m-node-menu__trigger').length).toBe(2);

    tree.querySelector<HTMLElement>('[data-node-id=c2] .tree__title')!.click();
    for (let i = 0; i < 4; i++) await settle();
    expect(store.currentChapterId()).toBe('c2');
    expect(store.scrollRequest()?.chapterId).toBe('c2');
    // An untitled chapter's heading is its placeholder title, set apart as the tree's is.
    const headings = Array.from(page.querySelectorAll('.book__chapter'));
    expect(headings.map((h) => [text(h), h.classList.contains('r2m-placeholder-title')])).toEqual([
      ['Jonathan Harker’s Journal', false],
      ['Untitled chapter 2', true],
    ]);

    // The reader bar is a labelled group of mixed widgets, not a toolbar: each keeps its own Tab stop (#471).
    const bar = page.querySelector('.book__toolbar')!;
    expect([bar.getAttribute('role'), bar.getAttribute('aria-label')]).toEqual(['group', 'Reader']);
    expect(page.querySelector('[role=toolbar]')).toBeNull();

    // The toolbar button hides the tree and the reader takes the width.
    const toggle = page.querySelector<HTMLButtonElement>('[aria-label="Hide structure"]')!;
    toggle.click();
    await page.rendered();
    expect(page.querySelector('r2m-structure-tree')).toBeNull();
    expect(page.querySelector('.book__body--tree-hidden')).not.toBeNull();
    expect(page.querySelector('[aria-label="Show structure"]')).not.toBeNull();
  });

  describe('structure tree layout (#313)', () => {
    beforeEach(() => localStorage.clear());
    afterEach(() => localStorage.clear());

    const body = (page: BookPage) => page.querySelector<HTMLElement>('.book__body')!;
    const treeWidth = (page: BookPage) => body(page).style.getPropertyValue('--book-tree-width');

    it('keeps the tree hidden after a reload', async () => {
      const first = await start('projects/dracula/book');
      first.page.querySelector<HTMLButtonElement>('[aria-label="Hide structure"]')!.click();
      await first.page.rendered();
      document.body.replaceChildren();

      const { page } = await start('projects/dracula/book');
      expect(page.querySelector('r2m-structure-tree')).toBeNull();
      expect(page.querySelector('r2m-splitter')).toBeNull();
      expect(page.querySelector('[aria-label="Show structure"]')).not.toBeNull();
    });

    it('sizes the tree column from the remembered width, and the gutter resizes it', async () => {
      localStorage.setItem('r2m.tree.width', '340');
      const { page } = await start('projects/dracula/book');
      expect(treeWidth(page)).toBe('340px');

      const splitter = page.querySelector('r2m-splitter')!;
      expect(splitter.getAttribute('aria-label')).toBe('Resize structure');
      expect(splitter.getAttribute('aria-valuenow')).toBe('340');
      expect(splitter.getAttribute('aria-valuemin')).toBe('220');
      splitter.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
      await page.rendered();
      expect(treeWidth(page)).toBe('356px');
      expect(localStorage.getItem('r2m.tree.width')).toBe('356');

      splitter.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
      await page.rendered();
      expect(treeWidth(page)).toBe('280px');
    });
  });

  describe('structure drawer on a narrow page (#652)', () => {
    let rects: { mockRestore(): void };
    beforeEach(() => {
      localStorage.clear();
      // happy-dom has no layout: the page area of a 390 px window.
      rects = spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (
        this: HTMLElement,
      ) {
        return new DOMRect(0, 0, this.localName === 'r2m-book-page' ? 343 : 0, 0);
      });
    });
    afterEach(() => {
      rects.mockRestore();
      localStorage.clear();
    });

    const toggle = (page: BookPage) =>
      page.querySelector<HTMLButtonElement>('.book__structure-toggle')!;
    const inert = (page: BookPage) =>
      ['.book__toolbar-controls', '.book__reader', 'r2m-pronunciation-panel'].map((s) =>
        page.querySelector(s)!.hasAttribute('inert'),
      );
    const said = (page: BookPage) => [
      toggle(page).getAttribute('aria-label'),
      toggle(page).getAttribute('aria-expanded'),
    ];

    it('starts closed, opens modal but for the toggle and node menu, and never saves', async () => {
      const { page } = await start('projects/dracula/book');
      expect(page.querySelector('r2m-structure-tree')).toBeNull();
      expect(said(page)).toEqual(['Show structure', 'false']);
      expect(inert(page)).toEqual([false, false, false]);

      toggle(page).click();
      await settle();
      expect(said(page)).toEqual(['Hide structure', 'true']);
      expect(inert(page)).toEqual([true, true, true]);
      expect(page.querySelector('r2m-node-menu')!.hasAttribute('inert')).toBe(false);
      expect(document.activeElement?.getAttribute('data-node-id')).toBe('c1');

      toggle(page).click();
      await settle();
      expect(page.querySelector('r2m-structure-tree')).toBeNull();
      expect(inert(page)).toEqual([false, false, false]);
      expect(document.activeElement).toBe(toggle(page));
      expect(localStorage.getItem('r2m.tree.open')).toBeNull();
    });

    it('a chapter pick closes it and moves focus to the reader', async () => {
      const { page, store } = await start('projects/dracula/book');
      toggle(page).click();
      await settle();
      page.querySelector<HTMLElement>('[data-node-id=c2] .tree__title')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(page.querySelector('r2m-structure-tree')).toBeNull();
      expect(store.currentChapterId()).toBe('c2');
      expect(document.activeElement).toBe(page.querySelector('.book__reader'));
    });

    it('stays closed for a book not read in, so nothing turns inert', async () => {
      api.on('GET', `${BASE}/book`, { ...OVERVIEW, hasContent: false, volumes: [] });
      const { page } = await start('projects/dracula/book');
      toggle(page).click();
      await settle();
      expect(said(page)).toEqual(['Show structure', 'false']);
      expect(page.querySelector('[inert]')).toBeNull();
    });
  });

  it('a receipt re-rendering the tree under an open Node menu keeps it on its trigger, and Escape returns focus to the node', async () => {
    const chapters = (first: string) => ({
      chapters: [
        { id: 'c1', title: first },
        { id: 'c2', title: 'Chapter 2' },
      ],
    });
    api.on('GET', `${BASE}/nodes/Part/p1/children`, chapters('Chapter 1'));
    const { page } = await start('projects/dracula/book');
    const tree = page.querySelector('nav.book__tree r2m-structure-tree')!;
    const titles = () =>
      Array.from(tree.querySelectorAll('.tree__title')).map((n) => n.textContent?.trim());
    const triggerOf = (id: string) =>
      tree.querySelector<HTMLButtonElement>(`[data-node-id=${id}] .r2m-node-menu__trigger`)!;
    const menu = page.querySelector('r2m-node-menu')!;
    const trigger = triggerOf('c2');
    trigger.click();
    await page.rendered();
    expect(menu.isOpen).toBe(true);
    expect(trigger.style.getPropertyValue('anchor-name')).toBe('--r2m-node-menu');

    // A rename from elsewhere: the receipt reads the tree again and re-renders it.
    api.on('GET', `${BASE}/nodes/Part/p1/children`, chapters('Renamed'));
    live.emit('receipt', {
      folder: 'dracula',
      mutationName: 'UpdateChapterTitleMutation',
      mutationId: 'm2',
      revision: 2,
      originId: 'elsewhere',
      isOwn: false,
      effects: {
        scope: 'Exact',
        createdId: null,
        createdParentId: null,
        facets: ['NodeTitle'],
        nodeIds: ['c1'],
        paragraphIds: [],
        paragraphItemIds: [],
        structural: [],
        changedNothing: false,
      },
    } as Receipt);
    const reads = () => api.calls('GET', `${BASE}/nodes/Part/p1/children`).length;
    await readsReach(reads, 2);
    await page.rendered();
    expect(titles()).toEqual(['Renamed', 'Chapter 2']);

    // The re-render kept the trigger element, so the panel's anchor is the one it opened on.
    expect(triggerOf('c2') === trigger).toBe(true);
    expect(trigger.isConnected).toBe(true);
    expect(trigger.style.getPropertyValue('anchor-name')).toBe('--r2m-node-menu');
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    expect(menu.isOpen).toBe(true);
    expect(menu.querySelector('[role="menu"]')?.getAttribute('aria-label')).toBe(
      'Actions for Chapter 2',
    );

    // And it still belongs to its node: focus is in the menu, Escape closes it and focus goes back there.
    expect(document.activeElement?.closest('[role="menu"]')).not.toBeNull();
    document.activeElement!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }),
    );
    await page.rendered();
    expect(menu.isOpen).toBe(false);
    expect(
      document.activeElement?.closest<HTMLElement>('[role="treeitem"]')?.dataset['nodeId'],
    ).toBe('c2');
  });

  it('a pause paragraph row carries a node-menu trigger for its inserts and delete', async () => {
    api.on('GET', `${BASE}/nodes/Chapter/c1/children`, {
      paragraphs: [
        DIALOG('p1'),
        {
          id: 'pp',
          isPauseParagraph: true,
          items: [
            {
              id: 'pp-i',
              itemType: 'ChapterPause',
              text: '',
              characterId: null,
              audioFileName: null,
              voiceInstructions: null,
              scriptLabel: null,
              speakerProtected: false,
              cueProtected: false,
              cueAsked: false,
              orderKey: 'a',
              isPause: true,
            },
          ],
        },
      ],
    });
    const { page } = await start('projects/dracula/book?mode=speakers');
    const pause = page.querySelector('.book__pause')!;
    const trigger = pause.querySelector<HTMLButtonElement>('.r2m-node-menu__trigger')!;
    expect(trigger.getAttribute('aria-label')).toBe('Actions for Chapter pause');
    trigger.click();
    await page.rendered();
    const entries = Array.from(page.querySelectorAll<HTMLElement>('[role="menu"] [data-entry]'));
    expect(entries.map((e) => e.dataset['entry'])).toEqual([
      'insert-node:Before',
      'insert-node:After',
      'delete',
    ]);
  });

  describe('chapter heading Node menu', () => {
    const headingTrigger = (page: BookPage, chapterId: string) =>
      page.querySelector<HTMLButtonElement>(
        `.book__heading[data-chapter-id=${chapterId}] .r2m-node-menu__trigger`,
      )!;
    const treeTrigger = (page: BookPage, chapterId: string) =>
      page.querySelector<HTMLButtonElement>(`[data-node-id=${chapterId}] .r2m-node-menu__trigger`)!;

    it.each(['read', 'speakers', 'audio'] as const)(
      'in %s mode offers exactly what the tree offers for the same chapter',
      async (mode) => {
        const { page } = await start(`projects/dracula/book?mode=${mode}`);
        await page.rendered();
        for (const id of ['c1', 'c2']) {
          const fromTree = await menuEntries(page, treeTrigger(page, id));
          expect(await menuEntries(page, headingTrigger(page, id))).toEqual(fromTree);
        }
      },
    );

    it("lists the chapter's entries, merges hidden at the ends, shortcuts following the mode", async () => {
      const { page } = await start('projects/dracula/book?mode=speakers');
      await page.rendered();
      expect(headingTrigger(page, 'c1').getAttribute('aria-label')).toBe(
        'Actions for Jonathan Harker’s Journal',
      );
      expect(await menuEntries(page, headingTrigger(page, 'c1'))).toEqual([
        'select-unprocessed',
        'attribute-node',
        'release-narration',
        'edit-title',
        'split',
        'merge-next',
        'insert-node:Before',
        'insert-node:After',
        'insert-node:AtStart',
        'insert-node:AtEnd',
        'delete',
      ]);
      const last = await menuEntries(page, headingTrigger(page, 'c2'));
      expect(last).toContain('merge-previous');
      expect(last).not.toContain('merge-next');
    });

    it('is disabled while the chapter is busy, as the tree trigger is', async () => {
      api.on('GET', `${BASE}/status`, {
        ...STATUS,
        nodes: {
          c1: {
            attributionRemaining: 2,
            audioRemaining: 0,
            review: 0,
            attributionQueued: 2,
            attributionProcessing: false,
            isDone: false,
          },
        },
        audio: { remaining: 0 },
      });
      const { page } = await start('projects/dracula/book');
      await page.rendered();
      expect(treeTrigger(page, 'c1').disabled).toBe(true);
      expect(headingTrigger(page, 'c1').disabled).toBe(true);
      expect(isOff(headingTrigger(page, 'c2')!)).toBe(false);
    });

    it('is disabled while the editor is locked', async () => {
      const { page, store } = await start('projects/dracula/book');
      await page.rendered();
      expect(isOff(headingTrigger(page, 'c1')!)).toBe(false);
      // A failed read leaves the view stale, which locks the editor.
      api.on('GET', `${BASE}/nodes/Part/p1/children`, () => problem(500, 'db locked'));
      await store.refresh();
      await page.rendered();
      expect(store.stale()).toContain('db locked');
      expect(blockedWith(headingTrigger(page, 'c1'))).toBe(STALE_READ_ONLY);
    });

    it('Edit title starts from the stored title and both panes show the new one after the save', async () => {
      const prompts: unknown[] = [];
      override(PromptService, {
        text: async (o: unknown) => (prompts.push(o), 'Dr. Seward’s Diary'),
      } as unknown as PromptService);
      api.on('POST', `${BASE}/commands`, { newEntityId: null });
      const { page, store } = await start('projects/dracula/book');
      await page.rendered();

      headingTrigger(page, 'c2').click();
      await page.rendered();
      page.querySelector<HTMLButtonElement>('[role="menu"] [data-entry=edit-title]')!.click();
      for (let i = 0; i < 4; i++) await settle();
      // An untitled chapter's rename starts empty, never from its placeholder.
      expect(prompts).toEqual([expect.objectContaining({ initial: '' })]);
      expect(api.calls('POST', `${BASE}/commands`).map((r) => r.body)).toEqual([
        { type: 'UpdateChapterTitle', chapterId: 'c2', title: 'Dr. Seward’s Diary' },
      ]);

      // The receipt's reload reads the stored title back.
      api.on('GET', `${BASE}/nodes/Part/p1/children`, {
        chapters: [
          { id: 'c1', title: 'Jonathan Harker’s Journal' },
          { id: 'c2', title: 'Dr. Seward’s Diary' },
        ],
      });
      await store.refresh();
      await page.rendered();
      expect(text(page.querySelector('.book__heading[data-chapter-id=c2] .book__chapter'))).toBe(
        'Dr. Seward’s Diary',
      );
      expect(text(page.querySelector('[data-node-id=c2] .tree__title'))).toBe('Dr. Seward’s Diary');
    });
  });

  describe('Volume and Part heading Node menu', () => {
    /** Two volumes (so both show), the first with two parts (so both show), one chapter each. */
    const startNested = async (path: string) => {
      api
        .on('GET', `${BASE}/book`, {
          ...OVERVIEW,
          volumes: [
            { id: 'v1', title: 'Book One' },
            { id: 'v2', title: null },
          ],
        })
        .on('GET', `${BASE}/nodes/Volume/v1/children`, {
          parts: [
            { id: 'pa', title: 'Arrival' },
            { id: 'pb', title: null },
          ],
        })
        .on('GET', `${BASE}/nodes/Part/pa/children`, { chapters: [{ id: 'c1', title: 'One' }] })
        .on('GET', `${BASE}/nodes/Part/pb/children`, { chapters: [{ id: 'c2', title: 'Two' }] })
        .on('GET', `${BASE}/nodes/Volume/v2/children`, { parts: [{ id: 'pc', title: null }] })
        .on('GET', `${BASE}/nodes/Part/pc/children`, { chapters: [{ id: 'c3', title: 'Three' }] })
        .on('GET', `${BASE}/nodes/Chapter/c3/children`, { paragraphs: [DIALOG('p4')] })
        .on('GET', `${BASE}/nodes/Chapter/c3/voices`, {});
      const started = await start(path);
      await started.store.openChapter('c2');
      await started.store.loadPrevious(false);
      await started.page.rendered();
      // Open the first volume in the tree, so its parts' triggers show there too.
      const toggle = started.page.querySelector<HTMLElement>(
        '[role=treeitem][data-node-id=v1] .tree__toggle',
      )!;
      if (toggle.closest('[aria-expanded=false]')) toggle.click();
      for (let i = 0; i < 4; i++) await settle();
      return started;
    };
    const headingTrigger = (page: BookPage, id: string) =>
      page.querySelector<HTMLButtonElement>(
        `.book__heading[data-node-id=${id}] .r2m-node-menu__trigger`,
      )!;
    const treeTrigger = (page: BookPage, id: string) =>
      page.querySelector<HTMLButtonElement>(
        `[role=treeitem][data-node-id=${id}] .r2m-node-menu__trigger`,
      )!;
    const choose = async (page: BookPage, id: string, entry: string) => {
      headingTrigger(page, id).click();
      await page.rendered();
      page.querySelector<HTMLButtonElement>(`[role="menu"] [data-entry=${entry}]`)!.click();
      for (let i = 0; i < 4; i++) await settle();
    };

    it.each(['read', 'speakers', 'audio'] as const)(
      'in %s mode offers exactly what the tree offers for the same Volume or Part',
      async (mode) => {
        const { page } = await startNested(`projects/dracula/book?mode=${mode}`);
        for (const id of ['v1', 'pa', 'pb']) {
          const fromTree = await menuEntries(page, treeTrigger(page, id));
          expect(fromTree.length).toBeGreaterThan(0);
          expect(await menuEntries(page, headingTrigger(page, id))).toEqual(fromTree);
        }
      },
    );

    it('hides the merges at the ends, as the tree does', async () => {
      const { page } = await startNested('projects/dracula/book?mode=speakers');
      expect(headingTrigger(page, 'pa').getAttribute('aria-label')).toBe('Actions for Arrival');
      const first = await menuEntries(page, headingTrigger(page, 'pa'));
      expect(first).toContain('merge-next');
      expect(first).not.toContain('merge-previous');
      expect(first).toContain('release-narration');
      const last = await menuEntries(page, headingTrigger(page, 'pb'));
      expect(last).toContain('merge-previous');
      expect(last).not.toContain('merge-next');
      const volume = await menuEntries(page, headingTrigger(page, 'v1'));
      expect(volume).toContain('merge-next');
      expect(volume).not.toContain('merge-previous');
      // No whole-volume release, as in the tree.
      expect(volume).not.toContain('release-narration');
    });

    it('is disabled while the node is busy or the editor is locked, as the tree trigger is', async () => {
      api.on('GET', `${BASE}/status`, {
        ...STATUS,
        nodes: {
          pa: {
            attributionRemaining: 2,
            audioRemaining: 0,
            review: 0,
            attributionQueued: 0,
            attributionProcessing: true,
            isDone: false,
          },
        },
        audio: { remaining: 0 },
      });
      const { page, store } = await startNested('projects/dracula/book');
      expect(treeTrigger(page, 'pa').disabled).toBe(true);
      expect(headingTrigger(page, 'pa').disabled).toBe(true);
      expect(isOff(headingTrigger(page, 'pb')!)).toBe(false);
      expect(isOff(headingTrigger(page, 'v1')!)).toBe(false);

      // A failed read leaves the view stale, which locks the editor.
      api.on('GET', `${BASE}/nodes/Part/pb/children`, () => problem(500, 'db locked'));
      await store.refresh();
      await page.rendered();
      expect(store.stale()).toContain('db locked');
      expect(blockedWith(headingTrigger(page, 'v1'))).toBe(STALE_READ_ONLY);
      expect(blockedWith(headingTrigger(page, 'pb'))).toBe(STALE_READ_ONLY);
    });

    it.each([
      ['v1', 'Book One', { type: 'UpdateVolumeTitle', volumeId: 'v1', title: 'Renamed' }],
      ['pb', '', { type: 'UpdatePartTitle', partId: 'pb', title: 'Renamed' }],
    ])(
      'Edit title on %s starts from the stored title, never the placeholder',
      async (id, initial, command) => {
        const prompts: unknown[] = [];
        override(PromptService, {
          text: async (o: unknown) => (prompts.push(o), 'Renamed'),
        } as unknown as PromptService);
        api.on('POST', `${BASE}/commands`, { newEntityId: null });
        const { page } = await startNested('projects/dracula/book');

        await choose(page, id, 'edit-title');
        expect(prompts).toEqual([expect.objectContaining({ initial })]);
        expect(api.calls('POST', `${BASE}/commands`).map((r) => r.body)).toEqual([command]);
      },
    );

    it('runs the shortcuts and Release narration as the tree does', async () => {
      api
        .on('GET', `${BASE}/nodes/Part/pa/paragraph-ids`, (_body, url) =>
          url.searchParams.get('unprocessedOnly') === 'true'
            ? [{ id: 'p2', chapterId: 'c1', partId: 'pa', volumeId: 'v1' }]
            : [],
        )
        .on('POST', `${BASE}/attribution/cues/preview`, CUE_PREVIEW)
        .on('POST', `${BASE}/attribution/enqueue`, { enqueued: 1 });
      const { page } = await startNested('projects/dracula/book?mode=speakers');
      const selection = use(SelectionStore, page);
      const release = mock(async () => true);
      use(SpeakerAssigner, page).releaseNarration = release;

      await choose(page, 'pa', 'select-unprocessed');
      expect(selection.ids()).toEqual(['p2']);

      await choose(page, 'v1', 'attribute-node');
      expect(attributeDialogTitle()).toBe('Attribute “Book One”');
      await answerAttribute('speakers');
      expect(api.calls('POST', `${BASE}/attribution/enqueue`).map((r) => r.body)).toEqual([
        { level: 'Volume', nodeId: 'v1', unprocessedOnly: true },
      ]);

      // The release names the part as it shows, placeholder title included.
      await choose(page, 'pb', 'release-narration');
      expect(release).toHaveBeenCalledWith('Part', 'pb', 'Untitled part 2');
      expect(selection.count()).toBe(0);
    });
  });

  it('a tree pick names the chapter in the URL', async () => {
    const { page } = await start('projects/dracula/book');
    page.querySelector<HTMLElement>('[data-node-id=c2] .tree__title')!.click();
    for (let i = 0; i < 4; i++) await settle();
    const last = navigation.calls.at(-1)!;
    expect(last.history).toBe('replace');
    expect(new URL(last.url).searchParams.get('chapter')).toBe('c2');
  });

  it('Enter on a focused tree chapter opens it, names it in the URL, marks it current and keeps the focus', async () => {
    const { page, store } = await start('projects/dracula/book');
    const item = (id: string) =>
      page.querySelector<HTMLElement>(`r2m-structure-tree [data-node-id=${id}]`)!;
    item('c2').focus();
    item('c2').dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }),
    );
    for (let i = 0; i < 4; i++) await settle();
    await page.rendered();

    expect(store.currentChapterId()).toBe('c2');
    expect(page.getAttribute('data-current-chapter')).toBe('c2');
    expect(new URL(navigation.calls.at(-1)!.url).searchParams.get('chapter')).toBe('c2');
    expect(item('c2').getAttribute('aria-current')).toBe('true');
    expect(item('c1').hasAttribute('aria-current')).toBe(false);
    // The query-only navigation must not re-render the page and drop the focus to the body.
    expect(document.activeElement?.closest('[role=treeitem]')).toBe(item('c2'));
  });

  it('expanding a tree node loads its children through the store', async () => {
    api
      .on('GET', `${BASE}/book`, {
        ...OVERVIEW,
        volumes: [
          { id: 'v1', title: 'One' },
          { id: 'v2', title: 'Two' },
        ],
      })
      .on('GET', `${BASE}/nodes/Volume/v2/children`, { parts: [{ id: 'p2', title: 'Late' }] })
      .on('GET', `${BASE}/nodes/Part/p2/children`, { chapters: [{ id: 'c3', title: 'Three' }] });
    const { page, store } = await start('projects/dracula/book');
    const tree = page.querySelector('r2m-structure-tree')!;
    const ids = () =>
      Array.from(tree.querySelectorAll<HTMLElement>('[role=treeitem]')).map(
        (n) => n.dataset['nodeId'],
      );
    expect(ids()).toEqual(['v1', 'v2']);

    tree.querySelector<HTMLElement>('[data-node-id=v2] .tree__toggle')!.click();
    for (let i = 0; i < 4; i++) await settle();
    expect([...store.expanded()]).toEqual(['v2']);
    expect(api.calls('GET', `${BASE}/nodes/Volume/v2/children`)).toHaveLength(1);
    await page.rendered();
    // A volume with one part shows that part's chapters directly (buildTree).
    expect(ids()).toEqual(['v1', 'v2', 'c3']);
  });

  it('an opened chapter stays current while the list moves on its own, until the reader scrolls', async () => {
    const { page } = await start('projects/dracula/book?chapter=c2');
    const list = page.querySelector('r2m-measured-list')!;
    const top = (type: string, index: number) =>
      list.dispatchEvent(new CustomEvent(type, { detail: index, bubbles: true }));
    await page.rendered();
    expect(page.getAttribute('data-current-chapter')).toBe('c2');

    // c1 prepended above c2, and the short c2 cannot reach the top: c1's header is on top.
    top('r2m-top-row', 0);
    await page.rendered();
    expect(page.getAttribute('data-current-chapter')).toBe('c2');

    top('r2m-reader-scroll', 0);
    await page.rendered();
    expect(page.getAttribute('data-current-chapter')).toBe('c1');
    // From then on the top row leads again.
    top('r2m-top-row', 3);
    await page.rendered();
    expect(page.getAttribute('data-current-chapter')).toBe('c2');
  });

  it('?chapter= opens at that chapter instead of the first', async () => {
    const { page, store } = await start('projects/dracula/book?chapter=c2');
    expect(store.window()).toContain('c2');
    expect(store.scrollRequest()?.chapterId).toBe('c2');
    expect(page.getAttribute('data-current-chapter')).toBe('c2');
    // c2 was read first; c1 only afterwards, when the edge check filled in the chapter before.
    const order = api.requests.map((r) => r.path);
    expect(order.indexOf(`${BASE}/nodes/Chapter/c2/children`)).toBeLessThan(
      order.indexOf(`${BASE}/nodes/Chapter/c1/children`),
    );
  });

  it.each([
    ['a chapter since deleted', 'c9'],
    ['an id that is no chapter id at all', 'not-a-chapter'],
  ])(
    '?chapter= naming %s opens the first chapter, says so, and drops the chapter from the URL',
    async (_, id) => {
      const { page, store } = await start(`projects/dracula/book?chapter=${id}`);
      expect(store.window()).toContain('c1');
      expect(store.window()).not.toContain(id);
      expect(page.getAttribute('data-current-chapter')).toBe('c1');
      expect(toasts).toContain(UNKNOWN_CHAPTER_MESSAGE);
      expect(new URL(navigation.calls.at(-1)!.url).searchParams.has('chapter')).toBe(false);
      // The unknown chapter is never read.
      expect(api.requests.some((r) => r.path.includes(`/nodes/Chapter/${id}/`))).toBe(false);
    },
  );

  it('?mode= sets the reader mode; switching mode mirrors it to the URL', async () => {
    const { page, store } = await start('projects/dracula/book?mode=audio');
    expect(store.mode()).toBe('audio');
    // Audio mode reads voices with the chapter and shows the voice line per item.
    expect(api.calls('GET', `${BASE}/nodes/Chapter/c1/voices`)).toHaveLength(1);
    const inC1 = (selector: string) =>
      page.querySelectorAll(`.r2m-paragraph[data-chapter-id=c1] ${selector}`).length;
    expect(inC1('[data-testid=voice-line]')).toBe(2);

    const group = page.querySelector('[role=radiogroup][aria-label="Reader mode"]')!;
    const radios = group.querySelectorAll<HTMLInputElement>('input[type=radio]');
    expect(Array.from(radios).map((r) => [r.value, r.checked])).toEqual([
      ['read', false],
      ['speakers', false],
      ['audio', true],
    ]);
    radios[1]!.checked = true;
    radios[1]!.dispatchEvent(new Event('change'));
    await settle();

    expect(store.mode()).toBe('speakers');
    const last = navigation.calls.at(-1)!;
    expect(last.history).toBe('replace');
    expect(new URL(last.url).searchParams.get('mode')).toBe('speakers');
    await page.rendered();
    expect(inC1('[data-testid=voice-line]')).toBe(0);
    expect(inC1('.r2m-item .r2m-speaker-chip')).toBe(2);

    // Back to Read drops the query.
    radios[0]!.checked = true;
    radios[0]!.dispatchEvent(new Event('change'));
    await settle();
    expect(new URL(navigation.calls.at(-1)!.url).searchParams.has('mode')).toBe(false);
  });

  describe('selection (tickets 12 and 13)', () => {
    const A = { chapterId: 'c1', partId: 'p1', volumeId: 'v1' };
    const bar = (page: BookPage) => page.querySelector('[data-testid=selection-bar]');
    /** The paragraph checkboxes of chapter 1 (the window may hold chapter 2 as well). */
    const rowBoxes = (page: BookPage) =>
      Array.from(
        page.querySelectorAll<HTMLInputElement>(
          '.r2m-paragraph[data-chapter-id=c1] > .r2m-paragraph__gutter input[type=checkbox]',
        ),
      );

    it('a tree checkbox selects the node and shows the action bar, whose Attribute reaches the workflow', async () => {
      api.on('GET', `${BASE}/nodes/Chapter/c1/paragraph-ids`, [
        { id: 'p1', chapterId: 'c1', partId: 'p1', volumeId: 'v1' },
        { id: 'p2', chapterId: 'c1', partId: 'p1', volumeId: 'v1' },
      ]);
      const { page } = await start('projects/dracula/book?mode=speakers');
      expect(bar(page)).toBeNull();

      page.querySelector<HTMLInputElement>('[data-node-id=c1] .tree__select')!.click();
      for (let i = 0; i < 4; i++) await settle();
      await page.rendered();

      expect(text(page.querySelector('[data-testid=selection-count]'))).toBe('2 paragraphs');
      expect(page.querySelector<HTMLInputElement>('[data-node-id=c1] .tree__select')!.checked).toBe(
        true,
      );
      expect(rowBoxes(page).map((b) => b.checked)).toEqual([true, true]);

      const attribute = mock(async () => undefined);
      use(SelectionWorkflow, page).attribute = attribute;
      page.querySelector<HTMLButtonElement>('[data-action=attribute-selection]')!.click();
      expect(attribute).toHaveBeenCalledTimes(1);
    });

    it('Bulk assign hands the selection to the assigner and is disarmed while attribution runs', async () => {
      const { page } = await start('projects/dracula/book');
      const selection = use(SelectionStore, page);
      const assigner = use(SpeakerAssigner, page);
      const assign = mock(async () => undefined);
      assigner.assign = assign;
      selection.toggle('p1', A, true);
      await page.rendered();

      const bulk = page.querySelector<HTMLButtonElement>('[data-action=bulk-assign]')!;
      expect(isOff(bulk!)).toBe(false);
      // happy-dom has no popover: the menu opens on the `toggle` event the browser would fire.
      const menu = page.querySelector('.book__bulk-menu')!;
      menu.dispatchEvent(Object.assign(new Event('toggle'), { newState: 'open' }));
      await page.rendered();
      await page.querySelector('r2m-speaker-menu')!.rendered();
      page.querySelector<HTMLButtonElement>('.r2m-speaker-menu__row')!.click();
      expect(assign).toHaveBeenCalledWith({ kind: 'selection', paragraphIds: ['p1'] }, 'h');

      live.queue.set({ attribution: { isBusy: true } } as unknown as QueueMessage);
      await page.rendered();
      // The same button, off with a reason; the wording is selection-bar-gates.spec's.
      expect(blockedWith(bulk)).not.toBeNull();
    });

    it('Audio mode swaps the paragraph checkboxes and bar for the items; the paragraph selection is kept aside', async () => {
      const { page } = await start('projects/dracula/book?mode=audio');
      const selection = use(SelectionStore, page);
      selection.toggle('p1', { chapterId: 'c1', partId: null, volumeId: null }, true);
      await page.rendered();

      expect(rowBoxes(page)).toEqual([]);
      expect(bar(page)).toBeNull();
      // The tree's checkboxes now select items, and read as unchecked over that selection.
      const treeBox = page.querySelector<HTMLInputElement>('[data-node-id=c1] .tree__select')!;
      expect(treeBox.getAttribute('aria-label')).toBe('Select items of Jonathan Harker’s Journal');
      expect(treeBox.checked).toBe(false);
      expect(selection.count()).toBe(1);
      // The item checkboxes are there, off for the lines nobody can read yet.
      const items = page.querySelectorAll<HTMLInputElement>(
        '.r2m-paragraph[data-chapter-id=c1] .r2m-item input[type=checkbox]',
      );
      expect(Array.from(items, (b) => b.disabled)).toEqual([true, true]);

      // An item selection brings its own bar, whose Generate audio reaches the workflow.
      use(AudioSelectionStore, page).toggle('p1-i', A, true);
      await page.rendered();
      expect(text(page.querySelector('[data-testid=selection-count]'))).toBe('1 item');
      expect(page.querySelector('[data-action=attribute-selection]')).toBeNull();
      const generate = mock(async () => undefined);
      use(SelectionWorkflow, page).generate = generate;
      page.querySelector<HTMLButtonElement>('[data-action=generate-audio-selection]')!.click();
      expect(generate).toHaveBeenCalledTimes(1);
    });

    it('a chapter heading menu runs the shortcuts and Release narration as the tree does', async () => {
      api
        .on('GET', `${BASE}/nodes/Chapter/c1/paragraph-ids`, (_body, url) =>
          url.searchParams.get('unprocessedOnly') === 'true'
            ? [{ id: 'p2', chapterId: 'c1', partId: 'p1', volumeId: 'v1' }]
            : [],
        )
        .on('POST', `${BASE}/attribution/cues/preview`, CUE_PREVIEW)
        .on('POST', `${BASE}/attribution/enqueue`, { enqueued: 1 });
      const { page } = await start('projects/dracula/book?mode=speakers');
      const selection = use(SelectionStore, page);
      const release = mock(async () => true);
      use(SpeakerAssigner, page).releaseNarration = release;
      const choose = async (chapterId: string, entry: string) => {
        page
          .querySelector<HTMLButtonElement>(
            `.book__heading[data-chapter-id=${chapterId}] .r2m-node-menu__trigger`,
          )!
          .click();
        await page.rendered();
        page.querySelector<HTMLButtonElement>(`[role="menu"] [data-entry=${entry}]`)!.click();
        for (let i = 0; i < 4; i++) await settle();
      };

      await choose('c1', 'select-unprocessed');
      expect(selection.ids()).toEqual(['p2']);

      await choose('c1', 'attribute-node');
      expect(attributeDialogTitle()).toBe('Attribute “Jonathan Harker’s Journal”');
      await answerAttribute('speakers');
      expect(api.calls('POST', `${BASE}/attribution/enqueue`).map((r) => r.body)).toEqual([
        { level: 'Chapter', nodeId: 'c1', unprocessedOnly: true },
      ]);

      // The release names the chapter as it shows, placeholder title included.
      await choose('c2', 'release-narration');
      expect(release).toHaveBeenCalledWith('Chapter', 'c2', 'Untitled chapter 2');
      expect(selection.count()).toBe(0);
    });

    it("a narration-only paragraph's menu releases that paragraph; a dialog row offers no release", async () => {
      const narration: ParagraphDto = {
        id: 'q1',
        isPauseParagraph: false,
        items: [{ ...DIALOG('q1').items[0]!, itemType: 'Narration', text: 'Q: Your name?' }],
      };
      api.on('GET', `${BASE}/nodes/Chapter/c1/children`, {
        paragraphs: [DIALOG('p1'), narration],
      });
      const { page } = await start('projects/dracula/book?mode=speakers');
      const release = mock(async () => true);
      use(SpeakerAssigner, page).releaseNarration = release;

      page
        .querySelector<HTMLButtonElement>('[data-paragraph-id=q1] .r2m-paragraph__menu button')!
        .click();
      await page.rendered();
      page
        .querySelector<HTMLButtonElement>('[role="menu"] [data-entry=release-narration]')!
        .click();
      for (let i = 0; i < 4; i++) await settle();
      expect(release).toHaveBeenCalledWith('Paragraph', 'q1', 'Q: Your name?');

      page
        .querySelector<HTMLButtonElement>('[data-paragraph-id=p1] .r2m-paragraph__menu button')!
        .click();
      await page.rendered();
      expect(page.querySelector('[role="menu"] [data-entry=release-narration]')).toBeNull();
    });
  });

  describe('Script labels (#701)', () => {
    beforeEach(() => {
      localStorage.clear();
      const scripted = DIALOG('p1');
      scripted.items[0]!.scriptLabel = 'Q.';
      api
        .on('GET', BASE, {
          folderName: 'dracula',
          title: 'Dracula',
          narrator: null,
          narratorOnlyMode: false,
          scriptFound: { chapters: [] },
          detectScripts: true,
        })
        .on('GET', `${BASE}/nodes/Chapter/c1/children`, { paragraphs: [scripted, DIALOG('p2')] });
    });
    afterEach(() => localStorage.clear());

    const toggle = (page: BookPage) =>
      page.querySelector<HTMLButtonElement>('[data-action=toggle-script-labels]');
    const labels = (page: BookPage) =>
      Array.from(page.querySelectorAll('.r2m-item__script-label'), ownText);

    it('the button sits beside Pronunciations, pressed, in Speakers mode only', async () => {
      const { page } = await start('projects/dracula/book?mode=speakers');
      expect(text(toggle(page))).toContain('Script labels');
      expect(toggle(page)!.getAttribute('aria-pressed')).toBe('true');
      expect(
        toggle(page)!
          .closest('.book__script-labels')!
          .previousElementSibling!.getAttribute('data-action'),
      ).toBe('toggle-pronunciations');
      expect(labels(page)).toEqual(['Q.']);

      for (const mode of ['read', 'audio']) {
        page
          .querySelector(`input[name=reader-mode][value=${mode}]`)!
          .dispatchEvent(new Event('change'));
        await settle();
        expect(toggle(page)).toBeNull();
        expect(labels(page)).toEqual([]);
      }
    });

    it('a book where import found no script has no button', async () => {
      api.on('GET', BASE, {
        folderName: 'dracula',
        title: 'Dracula',
        narrator: null,
        narratorOnlyMode: false,
        scriptFound: null,
        detectScripts: true,
      });
      const { page } = await start('projects/dracula/book?mode=speakers');
      expect(toggle(page)).toBeNull();
      expect(labels(page)).toEqual([]);
    });

    it('hides and shows the labels, and the next visit keeps the choice', async () => {
      const first = await start('projects/dracula/book?mode=speakers');
      toggle(first.page)!.click();
      await settle();
      expect(toggle(first.page)!.getAttribute('aria-pressed')).toBe('false');
      expect(labels(first.page)).toEqual([]);

      document.body.replaceChildren();
      const { page } = await start('projects/dracula/book?mode=speakers');
      expect(labels(page)).toEqual([]);
      toggle(page)!.click();
      await settle();
      expect(labels(page)).toEqual(['Q.']);
    });
  });

  describe('viewing a History step (ticket 32)', () => {
    it('reads at the step; the tabs and tree work, every edit control is off with the reason', async () => {
      use(StepView).view('dracula', 's8');
      const { page, store } = await start('projects/dracula/book');
      expect(api.requests.find((r) => r.path === `${BASE}/book`)?.search).toBe('?at=s8');

      const actions = page.querySelector<HTMLButtonElement>('[data-testid=book-actions]')!;
      expect(blockedWith(actions)).toBe(VIEWING_READ_ONLY);
      const triggers = Array.from(
        page.querySelectorAll<HTMLButtonElement>('.r2m-node-menu__trigger'),
      );
      expect(triggers.length).toBeGreaterThan(0);
      for (const trigger of triggers) {
        expect(blockedWith(trigger)).toBe(VIEWING_READ_ONLY);
      }

      // A tree click still opens a chapter.
      const tree = page.querySelector('r2m-structure-tree')!;
      tree.querySelector<HTMLElement>('[data-node-id=c2] .tree__title')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(store.currentChapterId()).toBe('c2');

      // The Reader mode tabs still switch.
      const radios = page.querySelectorAll<HTMLInputElement>('[aria-label="Reader mode"] input');
      radios[1]!.checked = true;
      radios[1]!.dispatchEvent(new Event('change'));
      await settle();
      expect(store.mode()).toBe('speakers');
    });

    it('back to current turns the edit controls on again', async () => {
      use(StepView).view('dracula', 's8');
      await start('projects/dracula/book');
      // The shell mounts the page afresh for the current project.
      const current = () => document.querySelector<BookPage>('r2m-book-page')!;
      const actions = () =>
        current().querySelector<HTMLButtonElement>('[data-testid=book-actions]')!;
      expect(blockedWith(actions())).toBe(VIEWING_READ_ONLY);

      use(StepView).clear('dracula');
      for (let i = 0; i < 4; i++) await settle();
      await current().rendered();

      expect(isOff(actions()!)).toBe(false);
      expect(blockedWith(actions())).toBeNull();
      const trigger = current().querySelector<HTMLButtonElement>('.r2m-node-menu__trigger')!;
      expect(isOff(trigger!)).toBe(false);
    });

    it('the selection bar keeps Clear but Attribute is off', async () => {
      use(StepView).view('dracula', 's8');
      const { page } = await start('projects/dracula/book');
      const box = page.querySelector<HTMLInputElement>(
        '.r2m-paragraph[data-paragraph-id=p1] input[type=checkbox]',
      )!;
      box.checked = true;
      box.dispatchEvent(new Event('change'));
      await page.rendered();

      const attribute = page.querySelector<HTMLButtonElement>('[data-action=attribute-selection]')!;
      expect(blockedWith(attribute)).toBe(VIEWING_READ_ONLY);
      expect(isOff(page.querySelector<HTMLButtonElement>('[data-action=clear-selection]')!)).toBe(
        false,
      );
    });

    it('the item selection bar keeps Clear but Generate audio is off', async () => {
      use(StepView).view('dracula', 's8');
      const { page } = await start('projects/dracula/book?mode=audio');
      use(AudioSelectionStore, page).toggle(
        'p1-i',
        { chapterId: 'c1', partId: 'p1', volumeId: 'v1' },
        true,
      );
      await page.rendered();

      const generate = page.querySelector<HTMLButtonElement>(
        '[data-action=generate-audio-selection]',
      )!;
      expect(blockedWith(generate)).toBe(VIEWING_READ_ONLY);
      expect(isOff(page.querySelector<HTMLButtonElement>('[data-action=clear-selection]')!)).toBe(
        false,
      );
    });
  });

  describe('a stale view (edit gate)', () => {
    it('turns Book actions off with the stale reason; the Pronunciations toggle stays', async () => {
      const { page, store } = await start('projects/dracula/book');
      // A failed read leaves the view stale.
      api.on('GET', `${BASE}/nodes/Part/p1/children`, () => problem(500, 'db locked'));
      await store.refresh();
      await page.rendered();
      expect(store.stale()).toContain('db locked');

      const actions = page.querySelector<HTMLButtonElement>('[data-testid=book-actions]')!;
      expect(blockedWith(actions)).toBe(STALE_READ_ONLY);
      const toggle = page.querySelector<HTMLButtonElement>('[data-action=toggle-pronunciations]')!;
      expect(isOff(toggle!)).toBe(false);
    });
  });

  describe('book actions (ticket 11)', () => {
    const open = async (page: BookPage) => {
      page.querySelector<HTMLButtonElement>('[data-testid=book-actions]')!.click();
      await page.rendered();
    };

    it('groups the entries under Pipeline headings, each with its label (guidance-primitives 18)', async () => {
      const { page } = await open1();
      const menu = page.querySelector('[aria-label="Book actions"][role=menu]')!;
      const shape = Array.from(
        menu.querySelectorAll<HTMLElement>('.r2m-menu__heading, [data-action]'),
        (e) =>
          e.dataset['action']
            ? `${e.dataset['action']}: ${text(e.querySelector('.r2m-menu__label'))}`
            : `# ${text(e)}`,
      );
      expect(shape).toEqual([
        '# Structure',
        'reread: Reread… (auto splits)',
        'manual-reread: Reread with split rules…',
        '# Speakers',
        'attribute: Attribute…',
        '# Text',
        'edit-with-ai: Edit with AI…',
        '# Titles and pauses',
        'add-titles: Add titles…',
        'add-pauses: Add pauses',
      ]);
    });

    it('Attribute… opens the dialog for the whole book', async () => {
      api
        .on('GET', `${BASE}/status`, { ...STATUS, waitingCues: { lines: 2, scriptLines: 0 } })
        .on('POST', `${BASE}/attribution/cues/preview`, CUE_PREVIEW)
        .on('POST', `${BASE}/attribution/cues/enqueue`, { lines: 2, skippedNoSpeaker: 0 });
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=attribute]')!.click();
      await settle();
      expect(attributeDialogTitle()).toBe('Attribute the whole book');
      await answerAttribute('cues');
      expect(api.calls('POST', `${BASE}/attribution/cues/enqueue`).map((r) => r.body)).toEqual([
        { level: 'Volume', nodeId: 'v1' },
      ]);
      expect(toasts).toEqual(['Queued 2 lines']);
    });

    it('Attribute… is off with the reason once no line is left for it', async () => {
      const { page } = await open1();
      const entry = page.querySelector<HTMLButtonElement>('[data-action=attribute]')!;
      const reason = 'Every line has a speaker and has been asked for a delivery cue';
      expect(blockedWith(entry)).toBe(reason);
      expect(text(entry.querySelector('.r2m-menu__hint'))).toBe(reason);
    });

    it('Add titles and Add pauses show their advice as a muted second line while Structure is unsettled', async () => {
      const { page } = await open1();
      const hint = (action: string) =>
        text(page.querySelector(`[data-action=${action}] .r2m-menu__hint`));
      expect(hint('add-titles')).toBe(
        'Usually done after Structure: a reread drops inserted titles.',
      );
      expect(hint('add-pauses')).toBe(
        'Usually done after Structure: a reread drops inserted pauses.',
      );
      expect(page.querySelector('[data-action=reread] .r2m-menu__hint')).toBeNull();
    });

    it('the hints go once Structure is confirmed', async () => {
      api.on('GET', `${BASE}/status`, {
        ...STATUS,
        checkpoints: { Structure: { state: 'Confirmed', stale: false, at: '2026-10-18' } },
      });
      const { page } = await open1();
      expect(page.querySelector('[data-action=add-titles] .r2m-menu__hint')).toBeNull();
      expect(page.querySelector('[data-action=add-pauses] .r2m-menu__hint')).toBeNull();
    });

    it('Add titles offers the levels that add navigation and sends the ticked ones in one request', async () => {
      api.on('GET', `${BASE}/book`, {
        ...OVERVIEW,
        volumes: [
          { id: 'v1', title: null },
          { id: 'v2', title: null },
        ],
        totalParts: 2,
        totalChapters: 6,
      });
      echoOwnReceipts(() => ({ newEntityId: null }));
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=add-titles]')!.click();
      await settle();
      const dialog = document.querySelector('r2m-add-titles-dialog')!;
      await dialog.rendered();
      // Two volumes, one part each, six chapters: book, volume and chapter add navigation.
      const boxes = Array.from(
        dialog.querySelectorAll<HTMLInputElement>('input[type=checkbox]'),
        (b) => b.name,
      );
      expect(boxes).toEqual(['book', 'volume', 'chapter']);
      expect(text(dialog.querySelector('.r2m-advice'))).toBe(
        'Usually done after Structure: a reread drops inserted titles.',
      );

      const volume = dialog.querySelector<HTMLInputElement>('input[name=volume]')!;
      volume.checked = false;
      volume.dispatchEvent(new Event('change'));
      await dialog.rendered();
      dialog.querySelector<HTMLButtonElement>('[data-action=apply-titles]')!.click();
      for (let i = 0; i < 8; i++) await settle();
      expect(api.calls('POST', `${BASE}/commands`).map((r) => r.body)).toEqual([
        { type: 'AddTitles', levels: ['Book', 'Chapter'] },
      ]);
      expect(toasts).toEqual(['Added book and chapter titles']);
    });

    it('a refused Add titles shows the refusal and no success', async () => {
      echoOwnReceipts((body) =>
        (body as { type: string }).type === 'AddTitles'
          ? problem(422, 'no chapters. Book, Volume, Part titles were added.')
          : { newEntityId: null },
      );
      api.on('GET', `${BASE}/book`, {
        ...OVERVIEW,
        volumes: [
          { id: 'v1', title: null },
          { id: 'v2', title: null },
        ],
        totalParts: 4,
        totalChapters: 8,
      });
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=add-titles]')!.click();
      await settle();
      const dialog = document.querySelector('r2m-add-titles-dialog')!;
      await dialog.rendered();
      dialog.querySelector<HTMLButtonElement>('[data-action=apply-titles]')!.click();
      for (let i = 0; i < 12; i++) await settle();
      expect(api.calls('POST', `${BASE}/commands`).map((r) => r.body)).toEqual([
        { type: 'AddTitles', levels: ['Book', 'Volume', 'Part', 'Chapter'] },
      ]);
      expect(toasts).toEqual(['problem: no chapters. Book, Volume, Part titles were added.']);
    });

    it('a cancelled Add titles sends nothing', async () => {
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=add-titles]')!.click();
      await settle();
      const dialog = document.querySelector('r2m-add-titles-dialog')!;
      await dialog.rendered();
      dialog.querySelector<HTMLButtonElement>('[data-action=cancel]')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(api.calls('POST', `${BASE}/commands`)).toHaveLength(0);
      expect(toasts).toEqual([]);
    });

    it('stay shut until the overview has loaded, so the entries cannot move under the pointer', async () => {
      const overview = Promise.withResolvers<BookOverviewDto>();
      api.on('GET', `${BASE}/book`, () => overview.promise);
      const { page } = await start('projects/dracula/book');
      const button = page.querySelector<HTMLButtonElement>('[data-testid=book-actions]')!;
      expect(button.disabled).toBe(true);

      overview.resolve(OVERVIEW);
      for (let i = 0; i < 4; i++) await settle();
      await page.rendered();
      expect(isOff(button!)).toBe(false);
    });

    it('Add pauses confirms with the chapter count, then posts its command through the editor', async () => {
      api.on('POST', `${BASE}/commands`, { newEntityId: null });
      const { page } = await open1();
      confirmAnswer = false;
      page.querySelector<HTMLButtonElement>('[data-action=add-pauses]')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(confirms).toEqual([
        {
          title: 'Add pauses?',
          message:
            'Inserts a pause between paragraphs and at the end of every chapter (2 chapters). ' +
            'Removing them later means deleting each one.',
          confirmLabel: 'Add pauses',
          destructive: false,
        },
      ]);
      expect(api.calls('POST', `${BASE}/commands`)).toHaveLength(0);

      confirmAnswer = true;
      await open(page);
      page.querySelector<HTMLButtonElement>('[data-action=add-pauses]')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(api.calls('POST', `${BASE}/commands`).map((r) => r.body)).toEqual([
        { type: 'AddPauses' },
      ]);
    });

    it('shows a busy "Saving…" chip on the toolbar while the write is in flight', async () => {
      const reply = Promise.withResolvers<unknown>();
      api.on('POST', `${BASE}/commands`, () => reply.promise);
      const { page } = await open1();
      expect(page.querySelector('[data-testid=book-saving]')).toBeNull();

      page.querySelector<HTMLButtonElement>('[data-action=add-pauses]')!.click();
      await settle();
      await page.rendered();
      const chip = page.querySelector('[data-testid=book-saving] .r2m-status-chip');
      expect(chip?.classList.contains('r2m-status-chip--busy')).toBe(true);
      expect(text(chip!)).toContain('Saving…');
      // Clearing once the write settles is the editor's `saving` (book-editor.spec).
      reply.resolve({ newEntityId: null });
    });

    it('Reread confirms destructively, then rereads', async () => {
      api.on('POST', `${BASE}/import`, undefined);
      confirmAnswer = false;
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=reread]')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(confirms).toEqual([
        expect.objectContaining({
          title: 'Reread the book?',
          destructive: true,
          confirmLabel: 'Delete and reread',
        }),
      ]);
      // Built by the Book actions module, the one the Overview uses too (#349).
      expect(confirms).toEqual([rereadAction.confirm({})]);
      expect(api.calls('POST', `${BASE}/import`)).toHaveLength(0);

      confirmAnswer = true;
      await open(page);
      page.querySelector<HTMLButtonElement>('[data-action=reread]')!.click();
      for (let i = 0; i < 6; i++) await settle();
      expect(api.calls('POST', `${BASE}/import`)).toHaveLength(1);
    });

    it('Reread names the confirmed and skipped steps it clears when a checkpoint row exists (guidance-primitives 14)', async () => {
      api.on('GET', `${BASE}/status`, {
        ...STATUS,
        nodes: {},
        audio: { remaining: 0 },
        checkpoints: { Structure: { state: 'Skipped', stale: false, at: '2026-10-18' } },
      });
      confirmAnswer = false;
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=reread]')!.click();
      for (let i = 0; i < 4; i++) await settle();
      expect(confirms[0]?.message).toContain('Clears your confirmed and skipped steps.');
    });

    it('offers Reread as an ordinary book only where import found a script (#699)', async () => {
      const ordinary = await open1();
      const entry = (page: BookPage) =>
        page.querySelector<HTMLButtonElement>('[data-action=reread-ordinary]');
      expect(entry(ordinary.page)).toBeNull();

      document.body.replaceChildren();
      api.on('GET', BASE, {
        folderName: 'dracula',
        title: 'Dracula',
        narrator: null,
        narratorOnlyMode: false,
        scriptFound: { chapters: [] },
        detectScripts: true,
      });
      api.on('POST', `${BASE}/import`, undefined);
      const { page } = await open1();
      expect(text(entry(page)!)).toContain('Reread as an ordinary book…');
      expect(entry(page)!.classList.contains('r2m-menu__item--destructive')).toBe(true);
      entry(page)!.click();
      for (let i = 0; i < 6; i++) await settle();
      expect(confirms).toEqual([ordinaryRereadAction.confirm({})]);
      expect(api.calls('POST', `${BASE}/import`).map((r) => r.body)).toEqual([
        { reread: true, detectScripts: false },
      ]);
    });

    it('hides Reread as an ordinary book for a Fountain file (#702)', async () => {
      api.on('GET', BASE, {
        folderName: 'dracula',
        title: 'Dracula',
        narrator: null,
        narratorOnlyMode: false,
        fileType: 'Fountain',
        scriptFound: { chapters: [] },
        detectScripts: true,
      });
      const { page } = await open1();
      expect(page.querySelector('[data-action=reread]')).not.toBeNull();
      expect(page.querySelector('[data-action=reread-ordinary]')).toBeNull();
    });

    it('Manual reread opens the dialog and sends its request', async () => {
      api.on('POST', `${BASE}/import/manual`, undefined);
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=manual-reread]')!.click();
      await settle();
      const dialog = document.querySelector('r2m-manual-reread-dialog')!;
      await dialog.rendered();
      const prefix = dialog.querySelector<HTMLInputElement>('input[data-level=chapter]')!;
      prefix.value = 'Chapter';
      prefix.dispatchEvent(new Event('input'));
      await dialog.rendered();
      dialog.querySelector<HTMLButtonElement>('.manual__submit')!.click();
      for (let i = 0; i < 6; i++) await settle();
      expect(api.calls('POST', `${BASE}/import/manual`).map((r) => r.body)).toEqual([
        {
          hasMultipleVolumes: false,
          hasMultipleParts: false,
          volume: null,
          part: null,
          chapter: { mode: 'Prefix', prefix: 'Chapter' },
        },
      ]);
    });

    it('Edit with AI opens the dialog over the editor and reports what it applied', async () => {
      const { page } = await open1();
      page.querySelector<HTMLButtonElement>('[data-action=edit-with-ai]')!.click();
      await settle();
      const dialog = document.querySelector('r2m-edit-with-ai-dialog')!;
      await dialog.rendered();
      expect(dialog.closest('dialog')?.className).toBe('r2m-dialog r2m-dialog--fullscreen');
      expect(dialog.data.editor).toBe(use(BookEditor, page));

      dialog.dispatchEvent(new CustomEvent('r2m-close', { detail: { applied: 2 } }));
      for (let i = 0; i < 4; i++) await settle();
      expect(document.querySelector('r2m-edit-with-ai-dialog')).toBeNull();
      expect(toasts).toEqual(['Applied 2 edits.']);
    });

    async function open1() {
      const started = await start('projects/dracula/book');
      await open(started.page);
      return started;
    }
  });

  // The policy (wait, drop, or drop and open) is `decideActionDeepLink`'s table in
  // action-deep-link.spec.ts; these
  // mount cases hold the page acting on it.
  describe('Action deep links, ?action= (guidance-primitives 18)', () => {
    /** The last navigation the page made, if it replaced the entry. */
    const lastReplace = () => navigation.calls.filter((c) => c.history === 'replace').at(-1)?.url;

    it("drops the param, keeping the rest of the query, and opens the overflow entry's dialog", async () => {
      await start('projects/dracula/book?mode=speakers&action=titles');
      for (let i = 0; i < 4; i++) await settle();
      expect(document.querySelectorAll('r2m-add-titles-dialog')).toHaveLength(1);
      const url = new URL(lastReplace()!);
      expect(url.searchParams.has('action')).toBe(false);
      expect(url.searchParams.get('mode')).toBe('speakers');
    });

    it('waits while the editor is locked, then opens exactly once', async () => {
      const reply = Promise.withResolvers<unknown>();
      echoOwnReceipts(() => reply.promise);
      const { page, router } = await start('projects/dracula/book');
      // A write in flight locks the editor.
      void use(BookEditor, page).run({ type: 'AddPauses' });
      await settle();
      router.navigate(router.path(), { query: { action: 'titles' } });
      for (let i = 0; i < 4; i++) await settle();
      expect(document.querySelector('r2m-add-titles-dialog')).toBeNull();
      expect(router.query().get('action')).toBe('titles');

      reply.resolve({ newEntityId: null });
      for (let i = 0; i < 6; i++) await settle();
      expect(document.querySelectorAll('r2m-add-titles-dialog')).toHaveLength(1);
      expect(router.query().get('action')).toBeNull();

      // The effect runs again on a new query: the dropped link doesn't open a second dialog.
      router.navigate(router.path(), { query: { mode: 'audio' } });
      for (let i = 0; i < 4; i++) await settle();
      expect(document.querySelectorAll('r2m-add-titles-dialog')).toHaveLength(1);
    });
  });

  it("the audio selection bar shows Generate audio's advice beside it", async () => {
    const { page } = await start('projects/dracula/book?mode=audio');
    use(AudioSelectionStore, page).add([
      { id: 'p1-i', chapterId: 'c1', partId: 'p1', volumeId: 'v1' },
    ]);
    await page.rendered();
    const bar = page.querySelector('[data-testid=selection-bar]')!;
    expect(text(bar.querySelector('.r2m-advice'))).toBe(
      "Text, Titles or Pauses aren't settled yet: changes there will need new audio.",
    );
  });

  it('a failed read shows the stale banner, and Refresh reads again', async () => {
    api.on('GET', `${BASE}/nodes/Chapter/c1/children`, () => problem(500, 'db locked'));
    const { page, store } = await start('projects/dracula/book');
    expect(store.stale()).toContain('db locked');
    const banner = page.querySelector('.book__stale')!;
    expect(text(banner)).toContain('This view may be out of date');

    api.on('GET', `${BASE}/nodes/Chapter/c1/children`, { paragraphs: [DIALOG('p1')] });
    banner.querySelector('button')!.click();
    for (let i = 0; i < 4; i++) await settle();
    expect(store.stale()).toBeNull();
    expect(page.querySelector('.book__stale')).toBeNull();
    expect(page.querySelectorAll('.r2m-paragraph[data-chapter-id=c1]').length).toBe(1);
  });

  it('marks the open reader when a Pronunciation saved elsewhere reaches it on the hub', async () => {
    const matches = `${BASE}/pronunciations/matches`;
    let report: PronunciationSpanReport = { pronunciations: [], spans: [] };
    api.on('GET', matches, () => report);
    const reads = () => api.calls('GET', matches).length;
    const { page } = await start('projects/dracula/book');
    await readsReach(reads, 1);
    expect(page.querySelector('.r2m-pron-mark')).toBeNull();

    report = {
      pronunciations: [{ id: 'pron', writtenForm: 'p1', spokenForm: 'PEE-one' }],
      spans: [{ itemId: 'p1-i', start: 1, length: 2, pronunciationId: 'pron', sentenceStart: 0 }],
    };
    live.emit('receipt', {
      folder: 'dracula',
      mutationName: 'SetPronunciationMutation',
      mutationId: 'm2',
      revision: 2,
      originId: 'elsewhere',
      isOwn: false,
      effects: {
        scope: 'Exact',
        createdId: 'pron',
        createdParentId: null,
        facets: ['Pronunciations'],
        nodeIds: [],
        paragraphIds: [],
        paragraphItemIds: [],
        structural: [],
        changedNothing: false,
      },
    } as Receipt);
    await readsReach(reads, 2);
    await page.rendered();

    const marks = page.querySelectorAll('.r2m-paragraph[data-paragraph-id=p1] .r2m-pron-mark');
    expect(Array.from(marks, (m) => m.textContent)).toEqual(['p1']);
  });
});

/** Waits until `reads` reaches `count`: a read again lands only after the debounce that bursts of signals share. */
async function readsReach(reads: () => number, count: number) {
  for (let waited = 0; reads() < count; waited += 10) {
    if (waited > REFETCH_DEBOUNCE_MS * 20) throw new Error(`${reads()} reads, expected ${count}`);
    await new Promise((r) => setTimeout(r, 10));
  }
  await settle();
}
