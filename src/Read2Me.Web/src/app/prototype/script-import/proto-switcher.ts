/** PROTOTYPE (#678) — throwaway. Floating bar: left/right = import message, up/down buttons = cues. */
import { html } from 'lit-html';
import { R2mElement, define } from '@app/core/element';
import * as S from './proto-store';
import { afterImport } from './proto-views';

const KEYS: S.V[] = ['A', 'B', 'C'];
const next = (v: S.V, d: number) => KEYS[(KEYS.indexOf(v) + d + 3) % 3]!;
const setFound = (v: S.V) => { S.found.set(v); S.save('found', v); };
const setCues = (v: S.V) => { S.cues.set(v); S.save('cues', v); };

class ProtoSwitcher extends R2mElement {
  protected override connected(): void {
    const onKey = (e: KeyboardEvent) => {
      if (e.defaultPrevented || (e.target as HTMLElement).closest?.('input, textarea, select, dialog, [contenteditable], [role=tree], [role=menu]')) return;
      const d = e.key === 'ArrowLeft' ? -1 : e.key === 'ArrowRight' ? 1 : 0;
      if (d) setFound(next(S.found(), d));
    };
    addEventListener('keydown', onKey);
    this.onDisconnect(() => removeEventListener('keydown', onKey));
  }
  protected template() {
    const group = (title: string, v: S.V, names: Record<S.V, string>, set: (v: S.V) => void) => html`<span class="ps-switch__group">
      <button type="button" aria-label="Previous ${title}" @click=${() => set(next(v, -1))}>◀</button>
      <span class="ps-switch__label">${title}<br /><strong>${v}</strong> ${names[v]}</span>
      <button type="button" aria-label="Next ${title}" @click=${() => set(next(v, 1))}>▶</button></span>`;
    const box = (label: string, s: typeof S.labelsOn, key: string) => html`<label><input type="checkbox" .checked=${s()} @change=${(e: Event) => { const on = (e.target as HTMLInputElement).checked; s.set(on); S.save(key, on ? '1' : '0'); }} /> ${label}</label>`;
    return html`<div class="ps-switch">
      ${group('Import message', S.found(), S.FOUND, setFound)} ${group('Delivery cues', S.cues(), S.CUES, setCues)}
      <span class="ps-switch__boxes">${box('Labels on lines', S.labelsOn, 'labels')} ${box('Some lines have audio', S.pretendAudio, 'audio')}</span>
      <button type="button" @click=${() => afterImport()}>Replay import</button>
    </div>`;
  }
}
define('r2m-proto-switcher' as 'r2m-confirm-dialog', ProtoSwitcher as never);
