import { html, nothing } from 'lit-html';
import { type BookNodeLevel, withLocal } from '@app/api';
import { topmostModal } from '@app/core/dialog';
import { R2mElement, define } from '@app/core/element';
import { Router } from '@app/core/router';
import { use } from '@app/core/services';
import { computed, signal, untracked } from '@app/core/signals';
import { adoptStyles } from '@app/core/styles';
import { LiveService } from '@app/live/live.service';
import { ConfirmService, confirmPermanent } from '@app/ui/dialogs';
import type { IconName } from '@app/ui/icons';
import { isComposing } from '@app/ui/keys';
import type { MeasuredList } from '@app/ui/measured-list';
import { menuHeading, menuItem, menuKeys } from '@app/ui/menu';
import { adviceLine, emptyState, gated, icon, skeleton, statusChip } from '@app/ui/partials';
import type { SpeakerMenu } from '@app/ui/speaker-menu';
import { ToastService } from '@app/ui/toast';
import { withTip } from '@app/ui/tooltip';
import { type StepActionId, adviceFor } from '../project/pipeline-steps';
import { ProjectStore } from '../project/project-store';
import { StepRunner } from '../project/step-runner';
import { addTitlesCommand, addedTitlesMessage } from './add-titles';
import { openAddTitlesDialog } from './add-titles-dialog';
import { AudioGenerator } from './audio-generator';
import {
  addPausesAction,
  canRereadAsOrdinary,
  ordinaryRereadAction,
  type RereadAction,
  rereadAction,
} from './book-actions';
import { BookEditor } from './book-editor';
import { BookStore } from './book-store';
import { type HeadingRef, type TreeNode, placeholderTitleClass } from './book-tree';
import { decideActionDeepLink } from './action-deep-link';
import { type ActionDeepLinkName, bookQuery, parseBookAddress } from './book-address';
import { openEditWithAiDialog } from './edit-with-ai/edit-with-ai-dialog';
import { openManualRereadDialog } from './manual-reread-dialog';
import { type NodeMenuRequest, nodeMenuTrigger } from './node-menu';
import {
  type ActionEntryId,
  LEVEL_OF_MENU_KIND,
  MENU_KIND_OF_LEVEL,
  type NodeMenuTarget,
} from './node-menu-entries';
import { paragraphRow } from './paragraph-row';
import type { PronunciationEditRequest } from './pronunciation-card';
import { PronunciationMarks } from './pronunciation-marks-store';
import type { PronunciationPanel } from './pronunciation-panel';
import { PronunciationPanelState } from './pronunciation-panel-store';
import { type PronunciationsDock, pronunciationsDock } from './pronunciation-dock';
import { TREE_DEFAULT_PX, TREE_MIN_PX, TreeLayout } from './tree-layout';
import { type ReaderGeometry, ReaderWindow, listGeometry } from './reader-window';
import {
  READER_MODES,
  type ReaderMode,
  type ReaderRow,
  type RowContext,
  buildRows,
} from './reader-rows';
import { NO_LIT, rowContext } from './row-context';
import { ScriptLabels } from './script-labels';
import { itemBarGates, paragraphBarGates } from './selection-bar-gates';
import { AudioSelectionStore, SelectionStore } from './selection-store';
import { type ActionNode, SelectionWorkflow } from './selection-workflow';
import { SpeakerAssigner } from './speaker-assigner';
import { buildRoster } from './speaker-roster';
import { StructureDrawer } from './structure-drawer';
import { structureNodeMenu } from './structure-node-menu';
import type { StructureTree } from './structure-tree';
import '@app/ui/measured-list';
import '@app/ui/speaker-menu';
import '@app/ui/splitter';
import './node-menu';
import './pronunciation-card';
import './pronunciation-panel';
import './pronunciation-pill';
import './structure-tree';
import bookCss from './book.css' with { type: 'text' };

adoptStyles(bookCss);

/** How often the viewport edges are checked; see {@link ReaderWindow.tick}. */
const EDGE_POLL_MS = 250;

/** The toast for a Book link to a chapter the book doesn't have (#383). */
export const UNKNOWN_CHAPTER_MESSAGE = "That chapter isn't in this book. Opened the first chapter.";

const MODE_LABELS: Record<ReaderMode, string> = {
  read: 'Read',
  speakers: 'Speakers',
  audio: 'Audio',
};

const SKELETON = [1, 2, 3, 4, 5, 6];
const BULK_MENU_ID = 'r2m-book-bulk-menu';
const ACTIONS_MENU_ID = 'r2m-book-actions-menu';

/**
 * `/projects/{folder}/book` (design §6.3, native-web 22–26): the structure tree beside a
 * virtual-scrolled window of adjacent chapters in `<r2m-measured-list>`. The mode (`?mode=`)
 * changes what each row shows, never where it is; `?chapter=` opens at a chapter. Rows are
 * partials rendered from the list's one effect: they read {@link ctx} there, so a live status
 * delta re-renders the visible rows and nothing else. The current chapter follows the list's top
 * row (`data-current-chapter`) and the tree, and the book reloads from live receipts through the
 * {@link BookStore}. One shared `<r2m-node-menu>` serves every tree node and row trigger.
 *
 * The paragraph selection (ticket 12) lives in Read and Speakers modes: row and tree checkboxes
 * and the tree's "Select unprocessed" over the {@link SelectionStore}, and the selection action
 * bar — Attribute… (its dialog, then gated by preflight), Bulk assign speaker, Clear. Audio mode (ticket 13) does
 * the same for items over the {@link AudioSelectionStore}: item and tree checkboxes, "Select
 * needs audio", and a bar with Generate audio and Clear through the {@link AudioGenerator}. The
 * page forwards tree checkboxes, node shortcuts, Release narration and both bars' queue buttons
 * to the {@link SelectionWorkflow}; Clear and Bulk assign stay here. The toolbar overflow holds
 * the book-level actions (Attribute… through the {@link StepRunner}, titles, pauses, Edit with AI, reread, manual reread); Edit with AI
 * (ticket 27) is `r2m-edit-with-ai-dialog`, full screen, applying through this page's
 * {@link BookEditor}.
 *
 * Below 700 px of page width (#652, {@link StructureDrawer}) the tree is an overlay drawer the page
 * makes modal while open: the rest of the page is inert but the toggle and the shared menu, and
 * Escape, the scrim, the toggle or a chapter pick close it. The Pronunciations toggle is an icon
 * there and the selection bar has its own row.
 *
 * In Speakers mode, a book where import found a script has a Script labels toggle (#701,
 * {@link ScriptLabels}), and its lines show the label the script printed.
 */
export class BookPage extends R2mElement {
  private readonly router = use(Router);
  private readonly live = use(LiveService);
  private readonly toast = use(ToastService);
  private readonly confirm = use(ConfirmService);
  private project!: ProjectStore;
  private store!: BookStore;
  private editor!: BookEditor;
  private selection!: SelectionStore;
  private audioSelection!: AudioSelectionStore;
  private assigner!: SpeakerAssigner;
  private generator!: AudioGenerator;
  /** The selection intents, which selection is active, and the tree's roll-up over it. */
  private workflow!: SelectionWorkflow;
  /** Runs Attribute… for the whole book, as the Overview's Speakers row does. */
  private runner!: StepRunner;
  /** The Pronunciation marks of the chapters in the reader (pronunciation ticket 15). */
  private readonly marks = new PronunciationMarks();
  /** The Pronunciations panel (pronunciation ticket 16): open or not, and what its editor holds. */
  private pronunciations!: PronunciationPanelState;
  /** The loaded items that have audio: the panel rows' with-audio counts. */
  private itemsWithAudio = computed<ReadonlySet<string>>(() => new Set());
  /** The structure tree's width and Show/Hide, remembered per browser (spec #309). */
  private readonly treeLayout = new TreeLayout();
  /** Script labels on or off, remembered per book and browser (#701). */
  private readonly scriptLabels = new ScriptLabels();
  /** The narrow page's layout, and the structure drawer it has instead of the tree column (#652). */
  private readonly drawer = new StructureDrawer();
  /** The drawer is on show, so the rest of the page is inert; a book not read in has no tree. */
  private readonly drawerOpen = computed(() => this.drawer.open() && !this.noContent());
  /** Docked or floating, from the measured Book body and tree widths (see {@link observeDock}). */
  private readonly dock = signal<PronunciationsDock>('docked');
  private dockObserver: ResizeObserver | null = null;
  private dockBody: Element | null = null;
  private dockTree: Element | null = null;
  /** The bulk-assign menu is open: its speaker menu is rendered fresh per open. */
  private readonly bulkOpen = signal(false);

  /** The reader window policy: edge loads, the opened chapter's scroll, the current chapter. */
  private reader!: ReaderWindow;
  private rows = computed<ReaderRow[]>(() => []);
  private ctx = computed<RowContext>(() => EMPTY_CONTEXT);
  private noContent = computed(() => false);
  /** The Script labels toggle is on offer: Speakers mode, in a book where import found a script. */
  private readonly offersScriptLabels = computed(
    () => this.store.mode() === 'speakers' && !!this.project.detail()?.scriptFound,
  );
  private roster = computed(() => buildRoster([], null));
  /** Bulk assign is disarmed while attribution runs anywhere (research §3). */
  private queueBusy = computed(() => false);

  protected override connected(): void {
    this.project = use(ProjectStore, this);
    this.store = use(BookStore, this);
    this.reader = new ReaderWindow(() => this.geometry(), this.store);
    this.editor = use(BookEditor, this);
    this.selection = use(SelectionStore, this);
    this.audioSelection = use(AudioSelectionStore, this);
    this.assigner = use(SpeakerAssigner, this);
    this.generator = use(AudioGenerator, this);
    this.workflow = use(SelectionWorkflow, this);
    this.runner = use(StepRunner, this);
    const { project, store, editor, selection, audioSelection, generator, workflow } = this;
    const pronunciations = (this.pronunciations = new PronunciationPanelState(
      () => this.querySelector<PronunciationPanel>('r2m-pronunciation-panel')?.dirty() === true,
    ));
    this.onDisconnect(() => pronunciations.dispose());
    this.itemsWithAudio = computed(() => {
      const ids = new Set<string>();
      for (const chapter of store.chapters()) {
        for (const paragraph of chapter.paragraphs) {
          for (const item of paragraph.items) if (item.audioFileName) ids.add(item.id);
        }
      }
      return ids;
    });
    this.effect(() => {
      const folder = store.folder();
      if (folder) untracked(() => pronunciations.follow(folder));
    });
    // The panel is off while a step is viewed.
    this.effect(() => {
      if (project.block() !== null) untracked(() => pronunciations.hide());
    });

    this.noContent = computed(() => store.overview()?.hasContent === false);
    this.rows = computed(() => buildRows(store.chapters(), store.mode()));
    this.roster = computed(() =>
      buildRoster(store.overview()?.characters ?? [], project.detail()?.narrator ?? null),
    );
    this.queueBusy = computed(() => this.live.queue()?.attribution.isBusy ?? false);

    this.ctx = computed(() =>
      rowContext({
        folder: store.folder(),
        mode: store.mode(),
        speakers: store.speakers(),
        paragraphStatus: project.paragraphs(),
        itemStatus: project.items(),
        voices: store.itemVoices(),
        reviews: store.reviews(),
        kind: workflow.kind(),
        selected: selection.selected(),
        selectedItems: audioSelection.selected(),
        narratorOnlyMode: workflow.narratorOnlyMode(),
        ancestry: store.ancestry(),
        roster: this.roster(),
        block: editor.block(),
        viewing: project.block() !== null,
        generating: generator.working(),
        marks: this.marks.marks().byItem,
        pronunciationsOpen: pronunciations.open(),
        lit: pronunciations.lit(),
        scriptLabels: this.offersScriptLabels() && this.scriptLabels.shown(store.folder() ?? ''),
      }),
    );

    // The reader's chapters, read (again): their Pronunciation marks follow, at the viewed step if any.
    this.effect(() => {
      const folder = store.folder();
      const chapterIds = store.chapters().map((c) => c.id);
      // Viewing a step (or going back to current) rereads the marks at that step.
      project.block();
      if (folder) untracked(() => this.marks.follow(folder, chapterIds));
    });
    this.onDisconnect(() => this.marks.close());

    this.effect(() => {
      const { mode } = parseBookAddress(this.router.query());
      untracked(() => store.setMode(mode));
    });

    this.effect(() => {
      const folder = project.folder();
      if (!folder) return;
      // The element outlives a change of project: the next book's visit starts with the drawer closed.
      untracked(() => this.drawer.close());
      untracked(() => void this.start(folder));
    });

    // An Action deep link (`?action=`): `decideActionDeepLink` decides; the page drops the param
    // before it opens the dialog, so the link opens exactly once.
    this.effect(() => {
      const outcome = decideActionDeepLink({
        action: parseBookAddress(this.router.query()).action,
        overview: store.overview(),
        pipelineLoaded: project.pipeline() !== null,
        viewing: project.block() !== null,
        blocked: editor.block() !== null,
      });
      if (outcome === 'wait') return;
      untracked(() => {
        this.router.replaceQuery(bookQuery({ action: null }));
        if (outcome !== 'drop') void this.actionDeepLinks[outcome.open]();
      });
    });

    this.effect(() => {
      const request = store.scrollRequest();
      if (!request) return;
      untracked(() => this.scrollToChapter(request.chapterId));
    });

    // The tree (native-web 23) reads the store; E2E reads this attribute.
    this.effect(() => {
      const current = store.currentChapterId();
      if (current) this.setAttribute('data-current-chapter', current);
      else this.removeAttribute('data-current-chapter');
    });

    this.observePage();
    // On the document, as the shell's drawer: focus may be on the page's toggle or nowhere.
    const onKeydown = (e: KeyboardEvent) => {
      if (isComposing(e)) return;
      if (e.key !== 'Escape' || e.defaultPrevented || !this.drawerOpen()) return;
      // A dialog or an open menu takes this Escape.
      if (topmostModal() || document.querySelector('.r2m-menu:popover-open')) return;
      e.preventDefault();
      this.closeDrawer();
    };
    document.addEventListener('keydown', onKeydown);
    this.onDisconnect(() => document.removeEventListener('keydown', onKeydown));

    const edges = setInterval(() => this.reader.tick(), EDGE_POLL_MS);
    this.onDisconnect(() => clearInterval(edges));
  }

  protected override updated(): void {
    this.observeDock();
  }

  /**
   * Follows the width of the page area (the shell's `<main>`, its padding included), not the
   * window's, so the rail and docked sheets count. The first measure is before the first render: a
   * phone never draws the desktop tree.
   */
  private observePage(): void {
    const area = this.closest('main') ?? this;
    const measure = () => {
      const wasNarrow = this.drawer.narrow();
      const inTree = this.querySelector('.book__tree')?.contains(document.activeElement) === true;
      this.drawer.setPageWidth(
        area.getBoundingClientRect().width,
        parseFloat(getComputedStyle(document.documentElement).fontSize) || 16,
      );
      if (!inTree || this.drawer.narrow() === wasNarrow) return;
      // The tree that held focus may have gone with the old layout.
      void this.rendered().then(() => {
        if (!this.querySelector('.book__tree')) this.focusToggle();
      });
    };
    measure();
    if (typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(measure);
    observer.observe(area);
    this.onDisconnect(() => observer.disconnect());
  }

  private focusToggle(): void {
    this.querySelector<HTMLElement>('.book__structure-toggle')?.focus();
  }

  /** The toolbar's Show/Hide structure: the drawer on a narrow page, else the saved setting. */
  private readonly toggleStructure = (): void => {
    if (!this.drawer.narrow()) this.treeLayout.setOpen(!this.treeLayout.open());
    else if (this.drawer.open()) this.closeDrawer();
    else this.openDrawer();
  };

  private openDrawer(): void {
    if (this.noContent()) return;
    this.drawer.show();
    // A selection in the reader keeps its Add pronunciation pill in the top layer, over the drawer.
    document.getSelection()?.removeAllRanges();
    void this.rendered().then(async () => {
      const tree = this.querySelector<StructureTree>('r2m-structure-tree');
      await tree?.rendered();
      if (!tree?.focusTabStop()) this.querySelector<HTMLElement>('.book__tree')?.focus();
    });
  }

  /** Closes the drawer and gives focus back to the toggle, or to the reader after a chapter pick. */
  private readonly closeDrawer = (focus: 'toggle' | 'reader' = 'toggle'): void => {
    this.drawer.close();
    void this.rendered().then(() => {
      if (focus === 'toggle') this.focusToggle();
      else this.querySelector<HTMLElement>('.book__reader')?.focus({ preventScroll: true });
    });
  };

  /**
   * Watches the Book body and its tree (spec #309): whenever either is replaced or resized, the
   * structure tree's max width follows the body and the Pronunciations panel docks or floats by
   * {@link pronunciationsDock}. The drawer is an overlay, so it counts as no tree.
   */
  private observeDock(): void {
    if (typeof ResizeObserver === 'undefined') return;
    const body = this.querySelector('.book__body');
    const tree = body?.querySelector(':scope > .book__tree:not(.book__tree--drawer)') ?? null;
    if (body === this.dockBody && tree === this.dockTree) return;
    if (!this.dockObserver) {
      const observer = (this.dockObserver = new ResizeObserver(() => this.measureBody()));
      this.onDisconnect(() => {
        observer.disconnect();
        this.dockObserver = this.dockBody = this.dockTree = null;
      });
    }
    this.dockObserver.disconnect();
    this.dockBody = body;
    this.dockTree = tree;
    if (body) this.dockObserver.observe(body);
    if (tree) this.dockObserver.observe(tree);
  }

  private measureBody(): void {
    const body = this.dockBody;
    if (!body) return;
    const bodyWidth = body.getBoundingClientRect().width;
    // The tree's max follows the body; its column then resizes and the observer measures again.
    this.treeLayout.setBodyWidth(bodyWidth);
    const tree = this.dockTree?.getBoundingClientRect().width ?? null;
    this.dock.set(pronunciationsDock(bodyWidth, tree));
  }

  protected template() {
    const store = this.store;
    const rows = this.rows();
    const stale = store.stale();
    const noContent = this.noContent();
    const narrow = this.drawer.narrow();
    // While the drawer is open only it, the toggle and the menus it opens take focus.
    const modal = this.drawerOpen();
    const treeOpen = narrow ? modal : this.treeLayout.open();
    const treeColumn = treeOpen && !narrow;
    const pronOpen = this.pronunciations.open();
    return html`
      <div
        class="book__toolbar ${narrow ? 'book__toolbar--narrow' : ''}"
        role="group"
        aria-label="Reader"
      >
        <button
          type="button"
          class="r2m-icon-button book__structure-toggle"
          aria-label=${treeOpen ? 'Hide structure' : 'Show structure'}
          aria-expanded=${treeOpen ? 'true' : 'false'}
          @click=${this.toggleStructure}
        >
          ${icon(treeOpen ? 'left_panel_close' : 'left_panel_open')}
        </button>
        <div class="book__toolbar-controls" ?inert=${modal}>
          <fieldset class="r2m-segmented" role="radiogroup" aria-label="Reader mode">
            ${READER_MODES.map(
              (m) =>
                html`<label>
                  <input
                    type="radio"
                    name="reader-mode"
                    .value=${m}
                    .checked=${store.mode() === m}
                    @change=${() => this.setMode(m)}
                  />
                  ${MODE_LABELS[m]}
                </label>`,
            )}
          </fieldset>
          ${noContent ? nothing : this.pronunciationsToggle(narrow)}
          ${this.offersScriptLabels() && !noContent ? this.scriptLabelsToggle(narrow) : nothing}
          ${narrow ? nothing : this.activeSelectionBar()}
          <span class="book__spacer"></span>
          ${
            this.editor.saving()
              ? html`<span class="book__saving" data-testid="book-saving"
                  >${statusChip({ status: 'busy', label: 'Saving…', compact: true })}</span
                >`
              : nothing
          }
          ${noContent ? nothing : this.bookActions()}
          ${narrow ? this.activeSelectionBar() : nothing}
        </div>
      </div>

      ${
        stale
          ? html`<div class="book__stale" role="alert" ?inert=${modal}>
              ${icon('sync_problem')}
              <span>This view may be out of date: ${stale}</span>
              <button type="button" class="r2m-button" @click=${this.refresh}>Refresh</button>
            </div>`
          : nothing
      }
      ${
        noContent
          ? emptyState(
              {
                icon: 'menu_book',
                headline: 'The book has not been read in yet',
                hint: 'Read it in from the project overview.',
              },
              [{ label: 'Go to overview', href: './' }],
            )
          : html`<div
              class="book__body ${treeColumn ? '' : 'book__body--tree-hidden'} ${
                pronOpen ? 'book__body--pron' : ''
              } ${pronOpen && this.dock() === 'floating' ? 'book__body--pron-floating' : ''}"
              style="--book-tree-width: ${this.treeLayout.width()}px"
            >
              ${
                modal
                  ? html`<div class="book__scrim" @click=${() => this.closeDrawer()}></div>`
                  : nothing
              }
              ${
                treeOpen
                  ? html`<nav
                        class="book__tree ${narrow ? 'book__tree--drawer' : ''}"
                        aria-label="Structure"
                        tabindex=${narrow ? '-1' : nothing}
                      >
                        <r2m-structure-tree
                          .nodes=${store.tree()}
                          .statuses=${this.project.nodes()}
                          .currentChapterId=${store.currentChapterId()}
                          .expandedIds=${store.expanded()}
                          .selection=${this.workflow.kind()}
                          .nodeStates=${this.workflow.nodeStates()}
                          .blocked=${this.editor.block()}
                          @expanded-change=${this.onExpandedChange}
                          @select-chapter=${this.onSelectChapter}
                          @toggle-node=${this.onToggleNode}
                          @node-action=${this.onNodeAction}
                        ></r2m-structure-tree>
                      </nav>
                      ${
                        treeColumn
                          ? html`<r2m-splitter
                              class="book__splitter"
                              .label=${'Resize structure'}
                              .value=${this.treeLayout.width()}
                              .min=${TREE_MIN_PX}
                              .max=${this.treeLayout.max()}
                              .defaultValue=${TREE_DEFAULT_PX}
                              @value-change=${this.onTreeResize}
                            ></r2m-splitter>`
                          : nothing
                      }`
                  : nothing
              }
              <section
                class="book__reader"
                aria-label="Chapter"
                tabindex=${narrow ? '-1' : nothing}
                ?inert=${modal}
                @r2m-node-menu-open=${this.onRowMenuOpen}
              >
                ${
                  rows.length === 0
                    ? skeleton(
                        'Loading chapter',
                        'book__skeleton',
                        SKELETON.map(() => html`<div class="book__skeleton-line"></div>`),
                      )
                    : nothing
                }
                <r2m-measured-list
                  class="book__viewport ${rows.length === 0 ? 'book__viewport--empty' : ''}"
                  .key=${rowKey}
                  .row=${this.renderRow}
                  .items=${rows}
                  @r2m-top-row=${this.onTopRow}
                  @r2m-reader-scroll=${this.onReaderScroll}
                ></r2m-measured-list>
              </section>
              <r2m-pronunciation-panel
                class="book__pron"
                ?inert=${modal}
                .state=${this.pronunciations}
                .folder=${store.folder()}
                .marks=${this.marks.marks()}
                .itemsWithAudio=${this.itemsWithAudio()}
                .block=${this.project.block()}
              ></r2m-pronunciation-panel>
            </div>`
      }
      <r2m-node-menu></r2m-node-menu>
      <r2m-pronunciation-card
        ?inert=${modal}
        .folder=${store.folder()}
        .marks=${this.marks.marks()}
        .block=${this.project.block()}
        @pronunciation-edit=${this.onPronunciationEdit}
      ></r2m-pronunciation-card>
      <r2m-pronunciation-pill
        ?inert=${modal}
        .state=${this.pronunciations}
        .block=${this.project.block()}
      ></r2m-pronunciation-pill>
    `;
  }

  /** The current mode's selection bar, while anything is selected. */
  private activeSelectionBar() {
    if (this.workflow.active().count() === 0) return nothing;
    return this.workflow.kind() === 'items' ? this.audioSelectionBar() : this.selectionBar();
  }

  /**
   * The toolbar's Pronunciations toggle (pronunciation ticket 16): off while a step is viewed, and
   * an icon button on a narrow page or beside Script labels when room is short.
   */
  private pronunciationsToggle(narrow: boolean) {
    const open = this.pronunciations.open();
    // Beside Script labels it is an icon when a selection leaves too little room (book.css).
    const mayBeIcon = narrow || this.offersScriptLabels();
    return gated(
      this.project.block(),
      (gate) =>
        html`<button
          type="button"
          class="${narrow ? 'r2m-icon-button' : 'r2m-button'} book__toggle ${
            open ? 'book__toggle--on' : ''
          }"
          aria-label=${mayBeIcon ? 'Pronunciations' : nothing}
          data-action="toggle-pronunciations"
          aria-pressed=${open ? 'true' : 'false'}
          ${gate.attrs(mayBeIcon ? 'Pronunciations' : undefined)}
          @click=${() => this.pronunciations.toggle()}
        >
          ${icon('text_to_speech')}
          ${narrow ? nothing : html`<span class="book__toggle-text">Pronunciations</span>`}
        </button>`,
    );
  }

  /**
   * The toolbar's Script labels toggle (#701). An icon button on a narrow page, and wherever the
   * toolbar is short of room (book.css), so its tooltip always names it.
   */
  private scriptLabelsToggle(narrow: boolean) {
    const folder = this.store.folder() ?? '';
    const on = this.scriptLabels.shown(folder);
    return withTip(
      'Script labels: the speaker labels printed in the script',
      'Script labels',
      (tip) =>
        html`<span class="book__script-labels"
          ><button
            type="button"
            class="${narrow ? 'r2m-icon-button' : 'r2m-button'} book__toggle ${
              on ? 'book__toggle--on' : ''
            }"
            aria-label="Script labels"
            aria-pressed=${on ? 'true' : 'false'}
            aria-describedby=${tip.describedBy}
            data-action="toggle-script-labels"
            data-tooltip=${tip.tooltip}
            @click=${() => this.scriptLabels.toggle(folder)}
          >
            ${icon('subtitles')}
            ${narrow ? nothing : html`<span class="book__toggle-text">Script labels</span>`}</button
          >${tip.description}</span
        >`,
    );
  }

  /** A mark's Edit pencil: the entry opens in the panel, its try-out the mark's sentence. */
  private readonly onPronunciationEdit = (e: Event): void => {
    const { pronunciationId, place } = (e as CustomEvent<PronunciationEditRequest>).detail;
    void this.pronunciations.edit(pronunciationId, place);
  };

  /** The paragraph selection's action bar (ticket 12): count, Attribute, Bulk assign speaker, Clear. */
  private selectionBar() {
    const count = this.selection.count();
    const { attribute, bulkAssign } = paragraphBarGates({
      block: this.editor.block(),
      working: this.workflow.working(),
      queueBusy: this.queueBusy(),
    });
    return html`<div
      class="book__selection"
      role="group"
      aria-label="Selection"
      data-testid="selection-bar"
    >
      <span class="book__selection-count" data-testid="selection-count"
        >${count} paragraph${count === 1 ? '' : 's'}</span
      >
      ${gated(
        attribute,
        (gate) =>
          html`<button
            type="button"
            class="r2m-button r2m-button--filled"
            data-action="attribute-selection"
            ${gate.attrs()}
            @click=${() => void this.workflow.attribute()}
          >
            ${icon('auto_awesome')} Attribute…
          </button>`,
      )}
      <span class="book__bulk">
        ${gated(
          bulkAssign,
          (gate) =>
            html`<button
              type="button"
              class="r2m-button r2m-button--stroked"
              data-action="bulk-assign"
              popovertarget=${BULK_MENU_ID}
              aria-haspopup="listbox"
              ${gate.attrs()}
            >
              ${icon('groups')} Bulk assign speaker ${icon('expand_more')}
            </button>`,
        )}
        <div
          id=${BULK_MENU_ID}
          popover
          class="r2m-menu book__bulk-menu"
          @toggle=${this.onBulkToggle}
          @pick=${(e: Event) => this.bulkAssign((e as CustomEvent<string>).detail)}
          @clear=${() => this.bulkAssign(null)}
          @create=${(e: Event) => this.bulkCreate((e as CustomEvent<string>).detail)}
        >
          ${
            this.bulkOpen()
              ? html`<r2m-speaker-menu .roster=${this.roster()}></r2m-speaker-menu>`
              : nothing
          }
        </div>
      </span>
      <button
        type="button"
        class="r2m-button"
        data-action="clear-selection"
        @click=${() => this.selection.clear()}
      >
        Clear
      </button>
    </div>`;
  }

  /** The item selection's action bar (ticket 13): count, Generate audio, Clear. */
  private audioSelectionBar() {
    const count = this.audioSelection.count();
    const { generate } = itemBarGates({
      block: this.editor.block(),
      working: this.workflow.working(),
      generating: this.generator.working(),
    });
    return html`<div
      class="book__selection"
      role="group"
      aria-label="Selection"
      data-testid="selection-bar"
    >
      <span class="book__selection-count" data-testid="selection-count"
        >${count} item${count === 1 ? '' : 's'}</span
      >
      ${gated(
        generate,
        (gate) =>
          html`<button
            type="button"
            class="r2m-button r2m-button--filled"
            data-action="generate-audio-selection"
            ${gate.attrs()}
            @click=${() => void this.workflow.generate()}
          >
            ${icon('graphic_eq')} Generate audio
          </button>`,
      )}
      ${adviceLine(this.advice('generateAudio'))}
      <button
        type="button"
        class="r2m-button"
        data-action="clear-selection"
        @click=${() => this.audioSelection.clear()}
      >
        Clear
      </button>
    </div>`;
  }

  /**
   * The toolbar overflow (ticket 11), grouped under Pipeline headings (guidance-primitives spec §5):
   * the book-level commands, each posting through the editor. An entry's advice is its second line.
   */
  private bookActions() {
    const entry = (
      action: string,
      label: string,
      glyph: IconName,
      run: () => void,
      hint: string | null = null,
      destructive = false,
    ) =>
      menuItem({
        action,
        label,
        icon: glyph,
        run,
        destructive,
        ...(hint === null ? {} : { hint }),
      });
    const block = withLocal(this.editor.block(), !this.store.overview());
    const detail = this.project.detail();
    return html`${gated(
        block,
        (gate) =>
          html`<button
            type="button"
            class="r2m-icon-button"
            aria-label="Book actions"
            aria-haspopup="menu"
            data-testid="book-actions"
            popovertarget=${ACTIONS_MENU_ID}
            ${gate.attrs()}
          >
            ${icon('more_vert')}
          </button>`,
      )}
      <div
        id=${ACTIONS_MENU_ID}
        popover
        class="r2m-menu"
        role="menu"
        aria-label="Book actions"
        @keydown=${menuKeys.keydown}
        @toggle=${menuKeys.toggle}
      >
        ${menuHeading('Structure')}
        ${entry('reread', 'Reread… (auto splits)', 'restart_alt', () => void this.reread())}
        ${entry('manual-reread', 'Reread with split rules…', 'tune', () => void this.rereadManually())}
        ${
          detail && canRereadAsOrdinary(detail)
            ? entry(
                'reread-ordinary',
                'Reread as an ordinary book…',
                'restart_alt',
                () => void this.reread(ordinaryRereadAction),
                null,
                true,
              )
            : nothing
        }
        <hr class="r2m-menu__divider" />
        ${menuHeading('Speakers')} ${this.attributeEntry()}
        <hr class="r2m-menu__divider" />
        ${menuHeading('Text')}
        ${entry('edit-with-ai', 'Edit with AI…', 'auto_fix_high', () => void this.editWithAi())}
        <hr class="r2m-menu__divider" />
        ${menuHeading('Titles and pauses')}
        ${entry(
          'add-titles',
          'Add titles…',
          'title',
          () => void this.addTitles(),
          this.advice('addTitles'),
        )}
        ${entry(
          'add-pauses',
          'Add pauses',
          'pause',
          () => void this.addPauses(),
          this.advice('addPauses'),
        )}
      </div>`;
  }

  /** Attribute… for the whole book: the Speakers row's action, off with the reason that row gives. */
  private attributeEntry() {
    const attribute = this.project
      .pipeline()
      ?.find((s) => s.id === 'Speakers')
      ?.actions.find((a) => a.id === 'attribute');
    const reason = attribute?.blockedReason ?? null;
    const hint = this.advice('attribute');
    return menuItem({
      action: 'attribute',
      label: 'Attribute…',
      icon: 'auto_awesome',
      run: () => void this.runner.act({ step: 'Speakers', action: 'attribute' }),
      block: withLocal(
        attribute && reason === null ? null : { reason },
        this.runner.busy() !== null,
      ),
      ...(hint ? { hint } : {}),
    });
  }

  /** The gutter's drag or key press: the user's own width, saved for every book. */
  private readonly onTreeResize = (e: Event): void => {
    this.treeLayout.setWidth((e as CustomEvent<number>).detail);
  };

  private readonly onExpandedChange = (e: Event): void => {
    const { node, expanded } = (e as CustomEvent<{ node: TreeNode; expanded: boolean }>).detail;
    this.store.setExpanded(node, expanded);
  };

  /** A tree pick opens the chapter and names it in the URL, so a reload or a shared link keeps it. */
  private readonly onSelectChapter = (e: Event): void => {
    const chapterId = (e as CustomEvent<string>).detail;
    void this.store.openChapter(chapterId);
    this.router.replaceQuery(bookQuery({ chapter: chapterId }));
    if (this.drawerOpen()) this.closeDrawer('reader');
  };

  /** Reads {@link ctx} inside the list's effect, so status deltas re-render only the rows. */
  private readonly renderRow = (row: ReaderRow) => {
    switch (row.kind) {
      case 'volume':
      case 'part':
        return this.headingRow(LEVEL_OF_MENU_KIND[row.kind], row);
      case 'chapter':
        return this.headingRow('Chapter', { ...row, id: row.chapterId });
      case 'paragraph':
        return html`<div class="book__row">
          ${paragraphRow(row.paragraph, row.chapterId, this.ctx(), row)}
        </div>`;
      case 'pause': {
        const target: NodeMenuTarget = {
          kind: 'pause-paragraph',
          id: row.paragraph.id,
          text: row.label,
          isFirst: row.isFirst,
          isLast: row.isLast,
        };
        return html`<div class="book__pause book__row" role="separator" aria-label=${row.label}>
          <span class="book__pause-label">${row.label}</span>
          <span class="book__pause-rule"></span>
          <span class="book__pause-menu"
            >${nodeMenuTrigger(target, { block: this.ctx().blocked })}</span
          >
        </div>`;
      }
    }
  };

  /**
   * A Volume, Part or Chapter heading with the node's Node menu trigger at the end of the row,
   * offering what the tree offers for it (structureNodeMenu).
   */
  private headingRow(level: BookNodeLevel, heading: HeadingRef) {
    const { id } = heading;
    const menu = structureNodeMenu({
      node: { level, id, rawTitle: heading.rawTitle },
      position: heading,
      selection: this.workflow.kind(),
      status: this.project.nodes()[id] ?? null,
      blocked: this.ctx().blocked,
    });
    return html`<div class="book__heading-row book__row">
      <div
        class="book__heading"
        data-chapter-id=${level === 'Chapter' ? id : nothing}
        data-node-id=${level === 'Chapter' ? nothing : id}
      >
        <h2 class="book__${MENU_KIND_OF_LEVEL[level]} ${placeholderTitleClass(heading)}">
          ${heading.title}
        </h2>
        <span class="book__heading-menu"
          >${nodeMenuTrigger(menu.target, { block: menu.block })}</span
        >
      </div>
    </div>`;
  }

  private setMode(mode: ReaderMode): void {
    this.store.setMode(mode);
    this.router.replaceQuery(bookQuery({ mode }));
  }

  private readonly onTopRow = (e: Event): void => this.topRow(e, false);

  /** The reader took over from an open: the chapter at the top is current again. */
  private readonly onReaderScroll = (e: Event): void => this.topRow(e, true);

  private topRow(e: Event, byReader: boolean): void {
    const row = this.rows()[(e as CustomEvent<number>).detail];
    if (row) this.reader.topRow(row.chapterId, byReader);
  }

  private readonly refresh = (): void => {
    void this.store.refresh();
  };

  // ---- selection (tickets 12 and 13) ----------------------------------------------------------------

  /** A tree checkbox: the workflow reads what the node holds into the mode's selection. */
  private readonly onToggleNode = (e: Event): void => {
    const { node, on } = (e as CustomEvent<{ node: TreeNode; on: boolean }>).detail;
    void this.workflow.toggleNode(node, on);
  };

  /** The tree's node menu shortcuts; a Book page heading's arrive through {@link onRowMenuOpen}. */
  private readonly onNodeAction = (e: Event): void => {
    const { node, action } = (e as CustomEvent<{ node: TreeNode; action: ActionEntryId }>).detail;
    void this.workflow.nodeAction(node, action);
  };

  /**
   * A reader row's menu opening (`NODE_MENU_OPEN`, on its way to the shared menu): rows have no
   * tree to take their actions, so the reader does. A Volume, Part or Chapter heading's go where
   * the tree's do; a paragraph's only one is a narration-only paragraph's Release narration.
   */
  private readonly onRowMenuOpen = (e: Event): void => {
    const request = (e as CustomEvent<NodeMenuRequest>).detail;
    const { target } = request;
    if (target.kind === 'volume' || target.kind === 'part' || target.kind === 'chapter') {
      const kind = target.kind;
      const level = LEVEL_OF_MENU_KIND[kind];
      const heading = this.store
        .chapters()
        .map((c) => (kind === 'chapter' ? c : c[kind]))
        .find((h) => h?.id === target.id);
      if (!heading) return;
      const node: ActionNode = { level, id: heading.id, title: heading.title };
      request.onAction = (action) => void this.workflow.nodeAction(node, action);
      return;
    }
    if (target.kind !== 'paragraph') return;
    request.onAction = (action) => {
      if (action === 'release-narration') {
        void this.workflow.releaseParagraph(target.id, target.text ?? '');
      }
    };
  };

  /** A pick, clear or create closes the menu, like a mat-menu item click. */
  private readonly onBulkToggle = (e: ToggleEvent): void => {
    const open = e.newState === 'open';
    this.bulkOpen.set(open);
    // Mouse or trackpad: type to search straight away, as the chip's menu does. Touch skips it.
    if (open && matchMedia('(pointer: fine)').matches) {
      void this.rendered().then(() =>
        this.querySelector<SpeakerMenu>('.book__bulk-menu r2m-speaker-menu')?.focusSearch(),
      );
    }
  };

  /** Top-layer calls are optional: happy-dom has no popover API (docs/agents/web/conventions.md, 11). */
  private closeMenu(id: string): void {
    const menu = this.querySelector<HTMLElement>(`#${id}`);
    if (menu?.matches(':popover-open')) menu.hidePopover?.();
  }

  private bulkAssign(characterId: string | null): void {
    this.closeMenu(BULK_MENU_ID);
    void this.assigner.assign(
      { kind: 'selection', paragraphIds: this.selection.ids() },
      characterId,
    );
  }

  private bulkCreate(name: string): void {
    this.closeMenu(BULK_MENU_ID);
    void this.assigner.createAndAssign(
      { kind: 'selection', paragraphIds: this.selection.ids() },
      name,
    );
  }

  // ---- book actions (ticket 11) -------------------------------------------------------------------

  /** What `?action=` opens, by query value: the same as the overflow entry (spec §5). */
  private readonly actionDeepLinks: Readonly<Record<ActionDeepLinkName, () => Promise<void>>> = {
    titles: () => this.addTitles(),
    'edit-ai': () => this.editWithAi(),
    'manual-reread': () => this.rereadManually(),
  };

  /** An action's advice line (spec §2) over the project's Pipeline steps, or null. */
  private advice(action: StepActionId): string | null {
    return adviceFor(action, this.project.pipeline() ?? []);
  }

  /**
   * Add titles (guidance-primitives spec §5): the dialog is its own confirm. One request for every
   * ticked level; a refusal is the editor's toast, which names the levels that had already landed.
   */
  private async addTitles(): Promise<void> {
    const overview = this.store.overview();
    if (!overview) return;
    const levels = await openAddTitlesDialog({
      volumes: overview.volumes.length,
      parts: overview.totalParts,
      chapters: overview.totalChapters,
      advice: this.advice('addTitles'),
    });
    if (!levels) return;
    if (await this.editor.run(addTitlesCommand(levels))) {
      this.toast.success(addedTitlesMessage(levels));
    }
  }

  /** Add pauses always asks (guidance-primitives spec §7): each pause is a delete to undo. */
  private async addPauses(): Promise<void> {
    const chapters = this.store.overview()?.totalChapters ?? 0;
    if (!(await confirmPermanent(addPausesAction.confirm(chapters)))) return;
    await this.editor.run(addPausesAction.command);
  }

  private async reread(action: RereadAction = rereadAction): Promise<void> {
    const ok = await this.confirm.confirm(action.confirm(this.project.status()?.checkpoints ?? {}));
    if (ok) await this.editor.reread(action);
  }

  private async rereadManually(): Promise<void> {
    const request = await openManualRereadDialog();
    if (request) await this.editor.rereadManually(request);
  }

  /**
   * Edit with AI. The dialog applies through {@link BookEditor} itself, so the reader is already
   * showing the result when it closes; this only reports what landed.
   */
  private async editWithAi(): Promise<void> {
    const folder = this.store.folder();
    if (!folder) return;
    const result = await openEditWithAiDialog(folder, this.editor);
    if (result) {
      this.toast.success(`Applied ${result.applied} edit${result.applied === 1 ? '' : 's'}.`);
    }
  }

  // ---- the window ---------------------------------------------------------------------------------

  private list(): MeasuredList<ReaderRow> | null {
    return this.querySelector<MeasuredList<ReaderRow>>('r2m-measured-list');
  }

  private async start(folder: string): Promise<void> {
    this.reader.reset(); // another project's chapter
    await this.store.open(folder);
    if (this.noContent()) return;
    // `?chapter=` wins over whatever the window holds: a reload may have opened the first chapter
    // while the overview was still loading.
    const { chapter } = parseBookAddress(this.router.query());
    if (chapter && !this.store.window().includes(chapter)) {
      if (await this.store.hasChapter(chapter)) return this.store.openChapter(chapter);
      // A Book link to a chapter the book doesn't have: the first chapter, and the address says so.
      this.router.replaceQuery(bookQuery({ chapter: null }));
      this.toast.info(UNKNOWN_CHAPTER_MESSAGE);
      if (this.store.window().length === 0) await this.store.openFirstChapter();
    } else if (this.store.window().length === 0) await this.store.openFirstChapter();
  }

  private scrollToChapter(chapterId: string): void {
    void this.rendered().then(() => this.reader.open(chapterId));
  }

  /** The list in chapters for the {@link ReaderWindow}; null with no list or no rows yet. */
  private geometry(): ReaderGeometry | null {
    const list = this.list();
    const rows = this.rows();
    return !list || rows.length === 0 ? null : listGeometry(list, rows);
  }
}

const rowKey = (row: ReaderRow) => row.key;

const EMPTY_CONTEXT: RowContext = {
  folder: '',
  mode: 'read',
  speakers: { names: {}, narrator: null },
  paragraphStatus: {},
  itemStatus: {},
  voices: {},
  reviews: {},
  selectable: false,
  selected: new Set(),
  itemSelectable: false,
  selectedItems: new Set(),
  narratorOnlyMode: false,
  ancestry: {},
  roster: [],
  blocked: null,
  playBlock: null,
  generating: false,
  marks: {},
  litMarks: NO_LIT,
  scriptLabels: false,
};

define('r2m-book-page', BookPage);

declare global {
  interface HTMLElementTagNameMap {
    'r2m-book-page': BookPage;
  }
}
