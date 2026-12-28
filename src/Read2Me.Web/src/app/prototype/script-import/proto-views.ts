/** PROTOTYPE (#678) — throwaway. The pieces each variant mounts on the real pages. */
import { type TemplateResult, html, nothing } from 'lit-html';
import type { ParagraphItemDto } from '@app/api';
import { openDialog } from '@app/core/dialog';
import { R2mElement, define } from '@app/core/element';
import { signal } from '@app/core/signals';
import { use } from '@app/core/services';
import { adoptStyles } from '@app/core/styles';
import type { PipelineStep, StepActionId } from '@app/pages/project/pipeline-steps';
import { bookLink } from '@app/pages/book/book-address';
import { ConfirmService } from '@app/ui/dialogs';
import { menuHeading, menuItem, menuKeys } from '@app/ui/menu';
import { icon, spinner } from '@app/ui/partials';
import * as S from './proto-store';
import css from './proto.css' with { type: 'text' };

adoptStyles(css);
const P = S.plural;

// ---- what import found -----------------------------------------------------------------------------

export function summary(): string {
  const t = S.totals();
  return `Found a script in ${P(t.chapters, 'chapter')}: ${P(t.speeches, 'line')}, ${P(t.people, 'speaker')} named by the script` +
    (t.open ? `, ${P(t.open, 'line')} still to work out.` : '.');
}
const shown = (l: S.LabelRow) => l.speaker ?? 'Attribution works it out';

/** The labels, chapter by chapter. A chapter name links to it in the book. */
export function reportTable(limit = 8, onNavigate?: () => void): TemplateResult {
  const f = S.folder() ?? '';
  return html`<div class="ps-report">
    ${(S.report()?.chapters ?? []).map((c) => html`<section class="ps-report__chapter">
      <h4>
        <a href=${bookLink(f, { mode: 'speakers', chapter: c.id })} @click=${onNavigate}>${c.title || 'Untitled chapter'}</a>
        <span class="ps-muted">${P(c.speeches, 'line')}${c.sections > 1 ? ` in ${c.sections} places` : ''}</span>
      </h4>
      <table>
        <thead><tr><th>Label</th><th>Speaker</th><th>Lines</th></tr></thead>
        <tbody>
          ${c.labels.slice(0, limit).map((l) => html`<tr>
            <td><code>${l.label}</code></td>
            <td class=${l.speaker ? '' : 'ps-muted'}>${shown(l)}</td><td>${l.count}</td>
          </tr>`)}
        </tbody>
      </table>
      ${c.labels.length > limit
        ? html`<p class="ps-muted">and ${P(c.labels.length - limit, 'more label')}: ${c.labels.slice(limit).map((l) => l.label).join(' ')}</p>`
        : nothing}
      <p class="ps-muted">${P(c.cues, 'direction')} kept as delivery cues, ${c.directions} read by the narrator.</p>
    </section>`)}
  </div>`;
}

export async function confirmReread(scripts: boolean): Promise<void> {
  const ok = await use(ConfirmService).confirm({
    title: scripts ? 'Reread and look for scripts?' : 'Reread as an ordinary book?',
    message: scripts
      ? 'Speaker labels leave the text and become speakers. This deletes all book data — attribution, generated audio, and edits — and clears your confirmed and skipped steps. This cannot be undone.'
      : 'Speaker labels go back into the text and are read aloud, and the speakers they gave are lost. This deletes all book data — attribution, generated audio, and edits — and clears your confirmed and skipped steps. This cannot be undone.',
    destructive: true, confirmLabel: 'Delete and reread',
  });
  if (ok) await S.rereadWith(scripts);
}

/** B: opens by itself after import, and again from the Import row. */
class ReportDialog extends R2mElement {
  protected template() {
    return html`<h2 class="r2m-dialog__title">This book has a script in it</h2>
      <div class="r2m-dialog__content">
        <p>${summary()} The labels were taken out of the text, so they are not read aloud.</p>
        ${reportTable(8, () => this.emit('r2m-close', null))}
      </div>
      <div class="r2m-dialog__actions">
        <button type="button" class="r2m-button ps-danger" @click=${() => { this.emit('r2m-close', null); void confirmReread(false); }}>
          ${icon('restart_alt')} Not a script: reread as an ordinary book…
        </button>
        <button type="button" autofocus class="r2m-button r2m-button--filled" @click=${() => this.emit('r2m-close', null)}>Looks right</button>
      </div>`;
  }
}
define('r2m-proto-report-dialog' as 'r2m-confirm-dialog', ReportDialog as never);
export const openReport = () => openDialog(document.createElement('r2m-proto-report-dialog'), { variant: 'wide' });

/** B: one Reread dialog, detection is a switch in it. */
class RereadDialog extends R2mElement {
  readonly #on = signal(!(S.report()?.off ?? false));
  protected template() {
    return html`<h2 class="r2m-dialog__title">Reread the book?</h2>
      <div class="r2m-dialog__content">
        <p>This deletes all book data — attribution, generated audio, and edits — and reprocesses the source file from scratch. This cannot be undone.</p>
        <label class="r2m-switch"><input type="checkbox" role="switch" .checked=${this.#on()} @change=${(e: Event) => this.#on.set((e.target as HTMLInputElement).checked)} /> Look for scripts</label>
        <p class="ps-muted">${this.#on() ? 'Speaker labels such as ALGERNON. or Q. become speakers and are not read aloud.' : 'Speaker labels stay in the text and are read aloud.'}</p>
      </div>
      <div class="r2m-dialog__actions">
        <button type="button" autofocus class="r2m-button" @click=${() => this.emit('r2m-close', null)}>Cancel</button>
        <button type="button" class="r2m-button r2m-button--filled r2m-button--danger" @click=${() => { this.emit('r2m-close', null); void S.rereadWith(this.#on()); }}>${icon('delete_forever')} Delete and reread</button>
      </div>`;
  }
}
define('r2m-proto-reread-dialog' as 'r2m-confirm-dialog', RereadDialog as never);
const openReread = () => openDialog(document.createElement('r2m-proto-reread-dialog'));

/** What follows a successful import, in the variant shown. */
export function afterImport() {
  if (!S.isScript()) return;
  if (S.found() === 'B') void openReport();
}

/** C: a strip under the chapter heading in the reader. */
const openStrips = signal<ReadonlySet<string>>(new Set());
export function chapterStrip(chapterId: string) {
  if (S.found() !== 'C') return nothing;
  const c = S.report()?.chapters.find((r) => r.id === chapterId);
  if (!c) return nothing;
  const open = openStrips().has(chapterId);
  return html`<div class="ps-strip">
    ${icon('chat')}<strong>Script</strong>
    <span>${P(c.speeches, 'line')} ·</span>
    ${(open ? c.labels : c.labels.slice(0, 5)).map((l) => html`<span class="ps-tag ${l.speaker ? '' : 'ps-tag--open'}" data-tooltip=${l.speaker ? `${l.label} is ${l.speaker}` : `${l.label} is not a name: attribution works out who it is`}><code>${l.label}</code> ${l.count}</span>`)}
    ${c.labels.length > 5 ? html`<button type="button" class="r2m-button" @click=${() => { const n = new Set(openStrips()); if (open) n.delete(chapterId); else n.add(chapterId); openStrips.set(n); }}>${open ? 'Fewer' : `${c.labels.length - 5} more`}</button>` : nothing}
    <button type="button" class="r2m-button ps-danger ps-strip__end" @click=${() => void confirmReread(false)}>Not a script…</button>
  </div>`;
}
export const treeMark = (nodeId: string) =>
  S.found() === 'C' && S.report()?.chapters.some((r) => r.id === nodeId) ? html`<span class="ps-mark" data-tooltip="Holds a script">Script</span>` : nothing;

// ---- the Overview ----------------------------------------------------------------------------------

const detailsOpen = signal(false);
export type ProtoStep = PipelineStep & { extra?: TemplateResult };
const act = (id: string, label: string, glyph: 'chat' | 'restart_alt' | 'record_voice_over' | 'info', more = {}) =>
  ({ id: id as StepActionId, label, icon: glyph, primary: false, blockedReason: null, ...more });

export function overviewSteps(steps: readonly PipelineStep[]): ProtoStep[] {
  const r = S.report();
  if (!r) return [...steps];
  const v = S.found(), script = S.isScript();
  return steps.map((step): ProtoStep => {
    if (step.id === 'Import' && step.state === 'done') {
      const reread = act('proto-reread', 'Reread… (auto splits)', 'restart_alt', { destructive: true });
      const back = act('proto-scripts-on', 'Reread and look for scripts…', 'restart_alt', { destructive: true });
      const off = act('proto-scripts-off', 'Reread as an ordinary book…', 'restart_alt', { destructive: true });
      const offText = r.off ? ' · read without looking for scripts' : '';
      if (v === 'A')
        return { ...step, detail: step.detail + offText,
          actions: [...step.actions, ...(script ? [off] : r.off ? [back] : [])],
          ...(script ? { extra: html`<div class="ps-found">
            <div class="ps-found__head">${icon('info')}<span>${summary()}</span>
              <button type="button" class="r2m-button" aria-expanded=${detailsOpen() ? 'true' : 'false'} @click=${() => detailsOpen.set(!detailsOpen())}>${detailsOpen() ? 'Hide labels' : 'Show labels'}</button></div>
            ${detailsOpen() ? reportTable() : nothing}</div>` } : {}) };
      if (v === 'B')
        return { ...step, detail: step.detail + (script ? ` · script in ${P(S.totals().chapters, 'chapter')}` : offText),
          actions: [...(script ? [act('proto-report', 'What import found…', 'info')] : []), reread] };
      return { ...step, detail: step.detail + offText,
        actions: [...step.actions, ...(r.off ? [back] : [])],
        ...(script ? { extra: html`<p class="ps-line">Script in ${r.chapters.slice(0, 4).map((c, i) => html`${i ? ', ' : ''}<a href=${bookLink(S.folder() ?? '', { mode: 'speakers', chapter: c.id })}>${c.title || 'Untitled chapter'}</a>`)}${r.chapters.length > 4 ? ` and ${r.chapters.length - 4} more` : ''}</p>` } : {}) };
    }
    if (step.id === 'Speakers' && step.state !== 'notStarted') {
      const wait = S.waiting(), c = S.cues(), running = S.run();
      const detail = `${step.detail}${wait ? ` · ${P(wait, 'line')} without a delivery cue yet` : ''}`;
      const actions = step.actions.map((a) => a.id !== 'attribute' ? a
        : { ...a, label: c === 'B' ? 'Attribute…' : a.label, id: (c === 'B' ? 'proto-attribute' : a.id) as StepActionId,
            // #677: open while a script line still waits for its cue
            blockedReason: c === 'B' || S.scriptWaiting() > 0 ? null : a.blockedReason });
      if (c === 'A') actions.splice(1, 0, act('proto-cues', 'Write delivery cues', 'record_voice_over', { blockedReason: wait ? null : 'Every line with a speaker has been asked' }));
      const progress = running ? html`<div class="ps-run">${spinner(16)} Writing delivery cues in ${running.scope}: ${running.done} of ${running.total}</div>` : undefined;
      const link = c === 'C' && wait && !running ? html`<p class="ps-line"><a href=${bookLink(S.folder() ?? '', { mode: 'speakers' })}>Write them from Speakers mode</a></p>` : undefined;
      const extra = progress ?? link;
      return { ...step, detail, actions, ...(extra ? { extra } : {}) };
    }
    return step;
  });
}

/** True when the prototype took the action. */
export async function overviewAct(action: string): Promise<boolean> {
  switch (action) {
    case 'proto-report': void openReport(); return true;
    case 'proto-reread': void openReread(); return true;
    case 'proto-scripts-off': void confirmReread(false); return true;
    case 'proto-scripts-on': void confirmReread(true); return true;
    case 'proto-cues': void S.writeCues(S.WHOLE); return true;
    case 'proto-attribute': void openAttribute(S.WHOLE); return true;
    case 'attribute':
      if (S.scriptWaiting() === 0) return false;
      void S.attributeSpeakers(); return true;
    default: return false;
  }
}

// ---- cues: B, one Attribute dialog -------------------------------------------------------------------

class AttributeDialog extends R2mElement {
  scope!: S.Scope;
  readonly #what = signal<'both' | 'cues'>('both');
  protected override connected() {
    // Nothing left to attribute: start on the only thing there is to do.
    if (S.tally(this.scope).noSpeaker === 0) this.#what.set('cues');
  }
  protected template() {
    const t = S.tally(this.scope), sel = this.scope.selection === true;
    const option = (value: 'both' | 'cues', label: string, note: string) => html`<label class="r2m-radio ps-option">
      <input type="radio" name="proto-what" .checked=${this.#what() === value} @change=${() => this.#what.set(value)} />
      <span>${label}<br /><span class="ps-muted">${note}</span></span></label>`;
    return html`<h2 class="r2m-dialog__title">Attribute ${this.scope.name}</h2>
      <div class="r2m-dialog__content"><fieldset class="r2m-radio-group ps-options" role="radiogroup" aria-label="What to write">
        ${option('both', 'Speakers and delivery cues', sel
          ? 'Every selected line. Speakers you assigned are replaced; speakers printed in the script are kept.'
          : `${P(t.noSpeaker, 'line')} with no speaker. Script lines that only lack a cue get one too.`)}
        ${option('cues', 'Delivery cues only', `${P(t.take.length, 'line')} with a speaker. No speaker changes.${t.withAudio ? ` ${t.withAudio} already have audio, discarded where the cue changes.` : ''}${t.noSpeaker ? ` Skips ${P(t.noSpeaker, 'line')} with no speaker.` : ''}`)}
      </fieldset></div>
      <div class="r2m-dialog__actions">
        <button type="button" class="r2m-button" @click=${() => this.emit('r2m-close', null)}>Cancel</button>
        <button type="button" autofocus class="r2m-button r2m-button--filled" @click=${() => {
          this.emit('r2m-close', null);
          if (this.#what() === 'cues') { void S.writeCues(this.scope, true); } else void S.attributeSpeakers();
        }}>${icon('auto_awesome')} Start</button>
      </div>`;
  }
}
define('r2m-proto-attribute-dialog' as 'r2m-confirm-dialog', AttributeDialog as never);
export function openAttribute(scope: S.Scope) {
  const d = document.createElement('r2m-proto-attribute-dialog') as unknown as AttributeDialog;
  d.scope = scope;
  return openDialog(d as unknown as HTMLElement);
}

// ---- cues: C, the counter in the reader's toolbar ------------------------------------------------------

export function cueCounter(mode: string, chapterId: string | null, selected: readonly string[]) {
  if (S.cues() !== 'C' || mode !== 'speakers' || S.lines().length === 0) return nothing;
  const running = S.run();
  const wait = S.waiting();
  if (running) return html`<span class="ps-run">${spinner(16)} Cues: ${running.done} of ${running.total}</span>`;
  const at = S.lines().find((l) => l.chapterId === chapterId);
  const row = (label: string, scope: S.Scope) => {
    const t = S.tally(scope);
    return menuItem({ label, icon: 'record_voice_over', disabled: t.take.length === 0,
      hint: `${P(t.take.length, 'line')}${t.noSpeaker ? `, skips ${t.noSpeaker} with no speaker` : ''}`, run: () => void S.writeCues(scope) });
  };
  return html`<button type="button" class="r2m-button r2m-button--stroked" popovertarget="ps-cue-menu" aria-haspopup="menu">
      ${icon('record_voice_over')} ${wait ? `${wait.toLocaleString('en')} without a cue` : S.lines().some((l) => l.speaker && !l.narrator) ? 'Cues done' : 'Delivery cues'} ${icon('expand_more')}
    </button>
    <div id="ps-cue-menu" popover class="r2m-menu" role="menu" aria-label="Write delivery cues" @keydown=${menuKeys.keydown} @toggle=${menuKeys.toggle}>
      ${menuHeading('Write delivery cues')}
      ${selected.length ? row('Selected paragraphs', S.paragraphScope(selected)) : nothing}
      ${at ? row('This chapter', S.nodeScope('Chapter', at.chapterId, 'this chapter')) : nothing}
      ${at ? row('This part', S.nodeScope('Part', at.partId, 'this part')) : nothing}
      ${row('Whole book', S.WHOLE)}
    </div>`;
}

// ---- rows in Speakers mode ------------------------------------------------------------------------------

export function lineLabel(item: ParagraphItemDto) {
  const label = S.labelsOn() ? S.labelOf(item) : null;
  if (label === null) return nothing;
  const named = item.characterId !== null;
  return html`<span class="ps-printed" data-tooltip=${named ? 'Printed in the script. Attribution keeps this speaker.' : 'Printed in the script. Attribution works out who this is.'}>${label}</span>`;
}
/** The reader's toolbar, Speakers mode, a book with a script only. */
export function labelsToggle(mode: string, narrow: boolean) {
  if (mode !== 'speakers' || !S.isScript()) return nothing;
  const on = S.labelsOn();
  return html`<button type="button" class="${narrow ? 'r2m-icon-button' : 'r2m-button'} book__pron-toggle ${on ? 'book__pron-toggle--on' : ''}" aria-label=${narrow ? 'Script labels' : nothing} aria-pressed=${on ? 'true' : 'false'} data-action="toggle-script-labels" data-tooltip="Show the speaker labels printed in the script" @click=${() => S.toggleLabels()}>${icon('subtitles')} ${narrow ? nothing : 'Script labels'}</button>`;
}
/** C only: says "not asked yet" apart from "asked, plain". */
export function missingCue(item: ParagraphItemDto) {
  if (S.cues() !== 'C' || item.voiceInstructions || item.characterId === null || item.itemType !== 'Character') return nothing;
  return html`<div class="r2m-item__cue ps-nocue">${S.asked().has(item.id) ? 'Plain' : 'No cue yet'}</div>`;
}
