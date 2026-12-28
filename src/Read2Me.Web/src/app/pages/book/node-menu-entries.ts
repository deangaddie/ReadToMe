import * as ProtoS from '@app/prototype/script-import/proto-store';
import type {
  InsertPosition,
  MergeDirection,
  NodeKind,
  BookNodeLevel,
  PauseKind,
  Placement,
  StructureAnchor,
  StructurePlacementDto,
  StructureRuleDto,
} from '@app/api';
import type { IconName } from '@app/ui/icons';

/**
 * The node menu's entry set (ticket 11, research §3 "Node menu"), as a pure function of the node's
 * kind and position and the book's Structure rules. The component renders whatever this returns;
 * the flows in `node-menu-commands.ts` turn a chosen entry into a command. The Insert group and the
 * lone-volume Delete render from the rules; only labels, icons and dialog wording live here.
 */

export type NodeMenuKind = 'volume' | 'part' | 'chapter' | 'paragraph' | 'item' | 'pause-paragraph';

/** A heading's menu kind for its level (the host's `BookNodeLevel`), and back. */
export const MENU_KIND_OF_LEVEL = {
  Volume: 'volume',
  Part: 'part',
  Chapter: 'chapter',
} as const satisfies Record<BookNodeLevel, NodeMenuKind>;

export const LEVEL_OF_MENU_KIND = {
  volume: 'Volume',
  part: 'Part',
  chapter: 'Chapter',
} as const satisfies Record<(typeof MENU_KIND_OF_LEVEL)[BookNodeLevel], BookNodeLevel>;

export interface NodeMenuTarget {
  kind: NodeMenuKind;
  id: string;
  /** The raw title (nodes), text (items) or pause label (pause paragraphs); null when untitled. */
  text: string | null;
  /** Position among siblings: merge entries hide at the ends. */
  isFirst: boolean;
  isLast: boolean;
  /** Items only: a pause item anchors no item insert (the host refuses it) and has no delivery cue. */
  isPause?: boolean;
  /** Items only: the item's delivery cue, which decides Add versus Edit/Remove; null when none. */
  cue?: string | null;
  /** Items only: the item has audio, which a cue edit discards, so the edit asks first. */
  hasAudio?: boolean;
  /**
   * Volumes, parts and chapters only: which selection the reader is in, so the shortcuts on offer
   * are the paragraph ones (ticket 12: select unprocessed, attribute) or the item ones (ticket 13:
   * select needs audio, generate audio). Absent when nothing is selectable.
   */
  selection?: SelectionKind;
  /**
   * Paragraphs only: every spoken item is narration and the reader selects paragraphs, so the
   * menu offers Release narration (CONTEXT.md "Release narration").
   */
  narrationOnly?: boolean;
}

/** What the reader selects: paragraphs (Read/Speakers modes) or items (Audio mode). */
export type SelectionKind = 'paragraphs' | 'items';

/** Entries that are not commands: the menu emits them for the tree to act on. */
export const ACTION_ENTRIES = [
  'select-unprocessed',
  'attribute-node',
  'select-needs-audio',
  'generate-audio-node',
  'release-narration',
  'proto-cues',
] as const;
export type ActionEntryId = (typeof ACTION_ENTRIES)[number];

export type MenuEntryId =
  | ActionEntryId
  | 'edit-title'
  | 'edit-text'
  | 'add-cue'
  | 'edit-cue'
  | 'remove-cue'
  | 'split'
  | 'merge-previous'
  | 'merge-next'
  | 'insert-before'
  | 'insert-after'
  | `insert-node:${Placement}`
  | `pause-${Lowercase<InsertPosition>}:${PauseKind}`
  | 'delete';

export type MenuGroup =
  | 'select'
  | 'release'
  | 'edit'
  | 'structure'
  | 'insert'
  | 'pause-before'
  | 'pause-after'
  | 'delete';

export interface MenuEntry {
  id: MenuEntryId;
  label: string;
  icon: IconName;
  group: MenuGroup;
  destructive?: boolean;
}

export const PAUSE_KINDS: readonly { kind: PauseKind; label: string }[] = [
  { kind: 'Pause', label: 'Pause' },
  { kind: 'ParagraphPause', label: 'Paragraph pause' },
  { kind: 'ChapterPause', label: 'Chapter pause' },
  { kind: 'PartPause', label: 'Part pause' },
  { kind: 'VolumePause', label: 'Volume pause' },
];

/** What a split at this kind creates, and so what its entry is called. */
const SPLIT_LABEL: Partial<Record<NodeMenuKind, string>> = {
  part: 'Split volume',
  chapter: 'Split part',
  paragraph: 'Split chapter',
  item: 'Split paragraph',
};

/** What the dialogs call each kind. */
export const WORD: Record<NodeMenuKind, string> = {
  volume: 'volume',
  part: 'part',
  chapter: 'chapter',
  paragraph: 'paragraph',
  item: 'item',
  'pause-paragraph': 'pause',
};

const NAME_LIMIT = 60;

/** What a confirm calls the node: its title or text (shortened), else "this paragraph". */
export function displayName(target: NodeMenuTarget): string {
  const text = target.text?.trim() ?? '';
  if (!text) return `this ${WORD[target.kind]}`;
  return text.length > NAME_LIMIT ? `${text.slice(0, NAME_LIMIT)}…` : text;
}

export const DELETE_LABEL: Record<NodeMenuKind, string> = {
  volume: 'Delete volume',
  part: 'Delete part',
  chapter: 'Delete chapter',
  paragraph: 'Delete paragraph',
  item: 'Delete item',
  'pause-paragraph': 'Delete pause',
};

/** Deleting a node that holds others says so in its confirm; leaves do not. */
export const HAS_CHILDREN: Record<NodeMenuKind, boolean> = {
  volume: true,
  part: true,
  chapter: true,
  paragraph: false,
  item: false,
  'pause-paragraph': false,
};

/**
 * What the menu knows of the book beyond the node: the host's Structure rules (from the overview)
 * and how many volumes the book holds (the overview always lists them all). Every insert entry,
 * what it creates, whether its dialog requires text and whether a node may be deleted comes from
 * these — no rule is written in the menu.
 */
export interface MenuBook {
  rules: readonly StructureRuleDto[];
  volumeCount: number;
}

/** The Structure rules entry each menu kind renders from. */
const RULE_ANCHOR: Record<NodeMenuKind, StructureAnchor> = {
  volume: 'Volume',
  part: 'Part',
  chapter: 'Chapter',
  paragraph: 'Paragraph',
  item: 'ParagraphItem',
  'pause-paragraph': 'PauseParagraph',
};

/** What the menu calls each kind a placement creates. */
export const CREATED_WORD: Record<NodeKind, string> = {
  Volume: 'volume',
  Part: 'part',
  Chapter: 'chapter',
  Paragraph: 'paragraph',
  ParagraphItem: 'item',
};

/** The rules entry for `kind`, or undefined when the table has none (not loaded yet). */
export function ruleFor(
  rules: readonly StructureRuleDto[],
  kind: NodeMenuKind,
): StructureRuleDto | undefined {
  return rules.find((r) => r.anchor === RULE_ANCHOR[kind]);
}

/** The placement as `kind`'s rule allows it, or undefined when it does not. */
export function placementFor(
  rules: readonly StructureRuleDto[],
  kind: NodeMenuKind,
  placement: Placement,
): StructurePlacementDto | undefined {
  return ruleFor(rules, kind)?.placements.find((p) => p.placement === placement);
}

export const PLACEMENT_WORDS: Record<Placement, string> = {
  Before: 'before',
  After: 'after',
  AtStart: 'at start',
  AtEnd: 'at end',
};

const RELEASE_ENTRY: MenuEntry = {
  id: 'release-narration',
  label: 'Release narration',
  icon: 'voice_over_off',
  group: 'release',
};

const PROTO_CUES: MenuEntry = { id: 'proto-cues', label: 'Write delivery cues', icon: 'record_voice_over', group: 'select' };

export function isActionEntry(id: MenuEntryId): id is ActionEntryId {
  return (ACTION_ENTRIES as readonly string[]).includes(id);
}

export function menuEntries(target: NodeMenuTarget, book: MenuBook): MenuEntry[] {
  const { kind } = target;
  const entries: MenuEntry[] = [];

  if (kind === 'volume' || kind === 'part' || kind === 'chapter') {
    if (target.selection === 'paragraphs') {
      entries.push(
        {
          id: 'select-unprocessed',
          label: 'Select unprocessed',
          icon: 'checklist',
          group: 'select',
        },
        {
          id: 'attribute-node',
          label: ProtoS.cues() === 'B' ? 'Attribute…' : 'Attribute unprocessed',
          icon: 'auto_awesome',
          group: 'select',
        },
      );
      if (ProtoS.cues() === 'A') entries.push(PROTO_CUES);
      // Unquoted speech (a Q:/A: transcript) was stamped narration at import; this hands it back
      // to the selection. No whole-book scope, so never on a volume.
      if (kind !== 'volume') entries.push(RELEASE_ENTRY);
    } else if (target.selection === 'items') {
      entries.push(
        {
          id: 'select-needs-audio',
          label: 'Select needs audio',
          icon: 'checklist',
          group: 'select',
        },
        {
          id: 'generate-audio-node',
          label: 'Generate audio for this node',
          icon: 'graphic_eq',
          group: 'select',
        },
      );
    }
    entries.push({ id: 'edit-title', label: 'Edit title', icon: 'edit', group: 'edit' });
  } else if (kind === 'item') {
    entries.push({ id: 'edit-text', label: 'Edit text', icon: 'edit', group: 'edit' });
    if (!target.isPause) entries.push(...cueEntries(target.cue));
  } else if (kind === 'paragraph' && target.narrationOnly) {
    // One unquoted line inside an otherwise quoted chapter.
    entries.push(RELEASE_ENTRY);
  }

  if (kind === 'paragraph' && ProtoS.cues() !== 'B' && ProtoS.lines().some((l) => l.paragraphId === target.id && l.speaker && !l.narrator))
    entries.push(PROTO_CUES);

  const split = SPLIT_LABEL[kind];
  if (split) entries.push({ id: 'split', label: split, icon: 'call_split', group: 'structure' });

  if (kind !== 'pause-paragraph') {
    if (!target.isFirst) {
      entries.push({
        id: 'merge-previous',
        label: 'Merge with previous',
        icon: 'merge',
        group: 'structure',
      });
    }
    if (!target.isLast) {
      entries.push({
        id: 'merge-next',
        label: 'Merge with next',
        icon: 'merge',
        group: 'structure',
      });
    }
  }

  // A pause item anchors no item insert: it is not a speech item to stand beside.
  const rule = kind === 'item' && target.isPause ? undefined : ruleFor(book.rules, kind);
  for (const { placement, creates } of rule?.placements ?? []) {
    entries.push({
      id: insertEntryId(kind, placement),
      label: `Insert ${CREATED_WORD[creates]} ${PLACEMENT_WORDS[placement]}`,
      icon: 'add',
      group: 'insert',
    });
  }

  if (kind === 'item') {
    for (const position of ['Before', 'After'] as const) {
      const group: MenuGroup = position === 'Before' ? 'pause-before' : 'pause-after';
      for (const { kind: pauseKind, label } of PAUSE_KINDS) {
        entries.push({
          id: `pause-${position.toLowerCase() as Lowercase<InsertPosition>}:${pauseKind}`,
          label,
          icon: 'pause',
          group,
        });
      }
    }
  }

  if (!atMinimumCount(kind, book)) {
    entries.push({
      id: 'delete',
      label: DELETE_LABEL[kind],
      icon: 'delete',
      group: 'delete',
      destructive: true,
    });
  }
  return entries;
}

/**
 * The book holds no more of this kind than its rule's minimum count, so the host refuses a delete.
 * The volume count is the one the menu knows; no other kind has a minimum today.
 */
function atMinimumCount(kind: NodeMenuKind, book: MenuBook): boolean {
  const minimum = ruleFor(book.rules, kind)?.minimumCount ?? 0;
  return kind === 'volume' && book.volumeCount <= minimum;
}

/** An item's inserts are InsertParagraphItem's entries; every other kind's are InsertNode's. */
function insertEntryId(kind: NodeMenuKind, placement: Placement): MenuEntryId {
  if (kind === 'item') return placement === 'Before' ? 'insert-before' : 'insert-after';
  return `insert-node:${placement}`;
}

/** Add on an item without a delivery cue; Edit and Remove on one with a cue. */
function cueEntries(cue: string | null | undefined): MenuEntry[] {
  return cue
    ? [
        { id: 'edit-cue', label: 'Edit delivery cue…', icon: 'record_voice_over', group: 'edit' },
        { id: 'remove-cue', label: 'Remove delivery cue', icon: 'backspace', group: 'edit' },
      ]
    : [{ id: 'add-cue', label: 'Add delivery cue…', icon: 'record_voice_over', group: 'edit' }];
}

/** The merge direction an entry names, or null for any other entry. */
export function mergeDirectionOf(id: MenuEntryId): MergeDirection | null {
  return id === 'merge-previous' ? 'Previous' : id === 'merge-next' ? 'Next' : null;
}

/** The InsertNode placement an entry names, or null for any other entry. */
export function nodeInsertOf(id: MenuEntryId): Placement | null {
  const match = /^insert-node:(Before|After|AtStart|AtEnd)$/.exec(id);
  return match ? (match[1] as Placement) : null;
}

/** The pause insertion an entry names, or null for any other entry. */
export function pauseInsertOf(
  id: MenuEntryId,
): { position: InsertPosition; kind: PauseKind } | null {
  const match = /^pause-(before|after):(\w+)$/.exec(id);
  if (!match) return null;
  return {
    position: match[1] === 'before' ? 'Before' : 'After',
    kind: match[2] as PauseKind,
  };
}
