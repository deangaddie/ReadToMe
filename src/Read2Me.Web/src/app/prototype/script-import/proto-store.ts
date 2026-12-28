/**
 * PROTOTYPE (#678) — throwaway, never merged. Two independent questions, three variants each:
 *   ?found=A|B|C  how the app says what import found, and where "read again as an ordinary book" lives
 *   ?cues=A|B|C   where Write delivery cues starts from
 * The script report is real (the host writes it at import). The cue run is simulated: no LLM is called.
 */
import { AttributionApi, BookApi, type ParagraphItemDto, ProjectsApi } from '@app/api';
import { use } from '@app/core/services';
import { signal } from '@app/core/signals';
import { ConfirmService } from '@app/ui/dialogs';
import { ToastService } from '@app/ui/toast';

export type V = 'A' | 'B' | 'C';
export const FOUND: Record<V, string> = {
  A: 'Note on the Import row',
  B: 'Report dialog after import',
  C: 'Shown in the book',
};
export const CUES: Record<V, string> = {
  A: 'Own action everywhere',
  B: 'One Attribute dialog',
  C: 'Counter in the reader',
};
export interface LabelRow { label: string; count: number; speaker: string | null }
export interface ChapterReport {
  id: string; title: string | null; sections: number; speeches: number; paragraphs: number;
  cues: number; directions: number; labels: LabelRow[];
}
export interface Report { off: boolean; chapters: ChapterReport[]; labels: Record<string, string> }
export interface Line {
  id: string; paragraphId: string; chapterId: string; partId: string; volumeId: string;
  speaker: boolean; narrator: boolean; cue: boolean; audio: boolean; script: boolean;
}
export type Scope = { name: string; pick: (l: Line) => boolean; selection?: boolean };

const saved = (key: string, fallback: string) =>
  new URLSearchParams(location.search).get(key) ?? sessionStorage.getItem(`proto-${key}`) ?? fallback;
const pick = (key: string): V => { const v = saved(key, 'A'); return v === 'B' || v === 'C' ? v : 'A'; };
export const found = signal<V>(pick('found'));
export const cues = signal<V>(pick('cues'));
/** Show the printed label beside each script line in Speakers mode. */
export const labelsOn = signal(true);
const labelsKey = () => `proto-labels:${folder()}`;
/** Remembered per book, in this browser. */
export function toggleLabels() { labelsOn.set(!labelsOn()); localStorage.setItem(labelsKey(), labelsOn() ? '1' : '0'); }
/** Pretend every tenth line has audio, to see the confirm. */
export const pretendAudio = signal(saved('audio', '0') === '1');
/** Rows are drawn in lit's repeat, outside the effect: read what they use inside it. */
export function track() { found(); cues(); labelsOn(); report(); asked(); }
export function save(key: string, value: string) { sessionStorage.setItem(`proto-${key}`, value); }

save('found', found()); save('cues', cues()); save('audio', pretendAudio() ? '1' : '0');

export const folder = signal<string | null>(null);
export const report = signal<Report | null>(null);
export const lines = signal<readonly Line[]>([]);
/** Cue asked, per item: only in this tab's memory. */
export const asked = signal<ReadonlySet<string>>(new Set());
export const run = signal<{ scope: string; done: number; total: number } | null>(null);

export const plural = (n: number, one: string, many = `${one}s`) => `${n.toLocaleString('en')} ${n === 1 ? one : many}`;
export const isScript = () => (report()?.chapters.length ?? 0) > 0;
export const totals = () => {
  const c = report()?.chapters ?? [];
  const sum = (f: (r: ChapterReport) => number) => c.reduce((n, r) => n + f(r), 0);
  const named = new Set(c.flatMap((r) => r.labels.map((l) => l.speaker).filter((s) => s !== null)));
  const open = c.flatMap((r) => r.labels).filter((l) => l.speaker === null).reduce((n, l) => n + l.count, 0);
  return { chapters: c.length, speeches: sum((r) => r.speeches), cues: sum((r) => r.cues), directions: sum((r) => r.directions), people: named.size, open };
};

export async function follow(f: string | null) {
  if (f === folder()) return;
  folder.set(f); report.set(null); lines.set([]); asked.set(new Set());
  labelsOn.set(localStorage.getItem(labelsKey()) !== '0');
  if (f) await reload();
}
export async function reload() {
  const f = folder();
  if (!f) return;
  const r = (await (await fetch(`/api/projects/${encodeURIComponent(f)}/proto-script`)).json()) as Report;
  if (folder() !== f) return;
  report.set(r);
  const api = use(BookApi);
  const all: Line[] = [];
  const book = await api.overview(f);
  const narratorId = '00000000-0000-0000-0000-000000000001';
  for (const v of book.volumes)
    for (const p of (await api.children(f, 'Volume', v.id)).parts ?? [])
      for (const c of (await api.children(f, 'Part', p.id)).chapters ?? [])
        for (const para of (await api.children(f, 'Chapter', c.id)).paragraphs ?? [])
          for (const i of para.items) {
            if (i.isPause) continue;
            all.push({
              id: i.id, paragraphId: para.id, chapterId: c.id, partId: p.id, volumeId: v.id,
              speaker: i.characterId !== null, narrator: i.itemType !== 'Character' || i.characterId === narratorId,
              cue: !!i.voiceInstructions, audio: !!i.audioFileName, script: i.id in r.labels,
            });
          }
  if (folder() === f) lines.set(all);
}

export function tally(scope: Scope) {
  const inScope = lines().filter((l) => scope.pick(l) && !l.narrator);
  const known = inScope.filter((l) => l.speaker);
  const never = known.filter((l) => !l.cue && !asked().has(l.id));
  const take = scope.selection ? known.filter((l) => !(l.cue && l.script)) : never;
  return {
    take, noSpeaker: inScope.length - known.length,
    withAudio: take.filter((l, i) => l.audio || (pretendAudio() && i % 10 === 0)).length,
  };
}
export const WHOLE: Scope = { name: 'the whole book', pick: () => true };
export const nodeScope = (level: string, id: string, name: string): Scope => ({
  name, pick: (l) => (level === 'Volume' ? l.volumeId : level === 'Part' ? l.partId : l.chapterId) === id,
});
export const paragraphScope = (ids: readonly string[]): Scope => {
  const set = new Set(ids);
  return { name: ids.length === 1 ? 'this paragraph' : `${ids.length} selected paragraphs`, pick: (l) => set.has(l.paragraphId), selection: true };
};
/** Lines "Attribute unprocessed" also picks up: from a script, with a speaker, never asked for a cue. */
export const scriptWaiting = () => tally(WHOLE).take.filter((l) => l.script).length;
export const waiting = (scope: Scope = WHOLE) => tally({ ...scope, selection: false }).take.length;

export async function writeCues(scope: Scope, sure = false): Promise<boolean> {
  const toast = use(ToastService);
  const t = tally(scope);
  const skipped = t.noSpeaker ? ` Skipped ${plural(t.noSpeaker, 'line')} with no speaker.` : '';
  if (t.take.length === 0) { toast.info(`No lines need a delivery cue.${skipped}`); return false; }
  if (!sure && t.withAudio > 0 && !(await use(ConfirmService).confirm({
    title: 'Write delivery cues?',
    message: `Asks for a cue on ${plural(t.take.length, 'line')} in ${scope.name}. ${t.withAudio} already ${t.withAudio === 1 ? 'has' : 'have'} audio, which is discarded where the cue changes.`,
    confirmLabel: 'Write delivery cues', destructive: true,
  }))) return false;
  toast.success(`Queued ${plural(t.take.length, 'line')} for a delivery cue.${skipped}`);
  const total = t.take.length, step = Math.max(1, Math.ceil(total / 25));
  run.set({ scope: scope.name, done: 0, total });
  const tick = (at: number) => {
    asked.set(new Set([...asked(), ...t.take.slice(at, at + step).map((l) => l.id)]));
    const done = Math.min(total, at + step);
    run.set(done < total ? { scope: scope.name, done, total } : null);
    if (done < total) setTimeout(() => tick(done), 200);
  };
  setTimeout(() => tick(0), 200);
  return true;
}
export async function attributeSpeakers() {
  use(ToastService).info('Prototype: this would run attribution as today.');
  void AttributionApi;
}

/** Real: re-imports the stored file with script detection on or off. */
export async function rereadWith(scripts: boolean): Promise<void> {
  const f = folder();
  if (!f) return;
  await fetch(`/api/projects/${encodeURIComponent(f)}/proto-script/${scripts ? 'on' : 'off'}`, { method: 'POST' });
  await use(ProjectsApi).import(f, true);
  asked.set(new Set());
  await reload();
  use(ToastService).success(scripts ? 'Book reread, looking for scripts' : 'Book reread as an ordinary book');
}
export function labelOf(item: ParagraphItemDto): string | null { return report()?.labels[item.id] ?? null; }
