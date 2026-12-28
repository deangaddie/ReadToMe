import type {
  AttributionApi,
  BookNodeLevel,
  CuePreviewDto,
  CuePreviewRequest,
  Guid,
} from '@app/api';
import { plural } from './permanent-changes';

/** What **Attribute…** covers: the place it was chosen from. */
export type AttributeScope =
  /** The whole book; the ids are its volumes, in book order. */
  | { readonly kind: 'book'; readonly volumeIds: readonly Guid[] }
  | {
      readonly kind: 'node';
      readonly level: BookNodeLevel;
      readonly id: Guid;
      readonly title: string;
    }
  | { readonly kind: 'selection'; readonly paragraphIds: readonly Guid[] };

/** The dialog's two choices: the attribution run, or the **Delivery cue run**. */
export type AttributeChoice = 'speakers' | 'cues';

/** What each run's toast counts. */
export const ATTRIBUTE_UNIT: Record<AttributeChoice, string> = {
  speakers: 'paragraph',
  cues: 'line',
};

/** The body of the preview read for a scope; the whole book is the empty one. */
export function previewRequest(scope: AttributeScope): CuePreviewRequest {
  switch (scope.kind) {
    case 'book':
      return {};
    case 'node':
      return { level: scope.level, nodeId: scope.id };
    case 'selection':
      return { paragraphIds: [...scope.paragraphIds] };
  }
}

export function attributeTitle(scope: AttributeScope): string {
  switch (scope.kind) {
    case 'book':
      return 'Attribute the whole book';
    case 'node':
      return `Attribute “${scope.title}”`;
    case 'selection':
      return `Attribute ${plural(scope.paragraphIds.length, 'selected paragraph')}`;
  }
}

/** Delivery cues only, once there is no speaker left to work out. */
export function startingChoice(preview: CuePreviewDto): AttributeChoice {
  return preview.unattributed === 0 ? 'cues' : 'speakers';
}

/** What **Speakers and delivery cues** would do. `script`: import found a script in this book. */
export function speakersNote(
  scope: AttributeScope,
  preview: CuePreviewDto,
  script: boolean,
): string {
  if (scope.kind === 'selection') {
    return 'Every selected line. Speakers already assigned are replaced; speakers printed in the script are kept.';
  }
  const n = preview.unattributed;
  const speakers =
    n === 0
      ? 'Every line has a speaker.'
      : `${plural(n, 'line')} ${n === 1 ? 'has' : 'have'} no speaker.`;
  return script ? `${speakers} Script lines that only lack a cue get one too.` : speakers;
}

/** What **Delivery cues only** would do. It is the run's one warning about audio. */
export function cuesNote(scope: AttributeScope, preview: CuePreviewDto): string {
  const { lines, linesWithAudio, skippedNoSpeaker } = preview;
  const none =
    scope.kind === 'selection'
      ? 'No line here can take a delivery cue.'
      : 'No line is waiting for a delivery cue.';
  const taken =
    scope.kind === 'selection'
      ? `${plural(lines, 'line')} with a speaker, including any that have a cue.`
      : `${plural(lines, 'line')} with a speaker and no cue yet.`;
  return [
    lines === 0 ? none : `${taken} No speaker changes.`,
    ...(linesWithAudio > 0
      ? [
          `${linesWithAudio} of them ${linesWithAudio === 1 ? 'has' : 'have'} audio, discarded where the cue changes.`,
        ]
      : []),
    ...(skippedNoSpeaker > 0 ? [`Skips ${plural(skippedNoSpeaker, 'line')} with no speaker.`] : []),
  ].join(' ');
}

/**
 * Sends the chosen run. The whole book is one enqueue per volume, awaited in book order: the queue
 * works in arrival order, so parallel requests could start volume 3 before volume 1.
 */
export async function enqueueAttribute(
  api: AttributionApi,
  folder: string,
  scope: AttributeScope,
  choice: AttributeChoice,
): Promise<{ enqueued: number }> {
  if (scope.kind === 'selection') {
    const ids = [...scope.paragraphIds];
    return choice === 'speakers'
      ? api.enqueueParagraphs(folder, ids)
      : { enqueued: (await api.enqueueCuesForParagraphs(folder, ids)).lines };
  }
  const nodes =
    scope.kind === 'node'
      ? [{ level: scope.level, nodeId: scope.id }]
      : scope.volumeIds.map((nodeId) => ({ level: 'Volume' as const, nodeId }));
  let enqueued = 0;
  for (const node of nodes) {
    enqueued +=
      choice === 'speakers'
        ? (await api.enqueue(folder, { ...node, unprocessedOnly: true })).enqueued
        : (await api.enqueueCues(folder, node)).lines;
  }
  return { enqueued };
}
