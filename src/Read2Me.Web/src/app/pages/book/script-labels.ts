import { signal } from '@app/core/signals';

const KEY_PREFIX = 'r2m.script-labels.';

/**
 * Whether the reader shows a book's Script labels: on to begin with, and remembered per book in
 * this browser. Storage failures (private mode, blocked storage) degrade to shown and an in-memory
 * choice, never to an error.
 */
export class ScriptLabels {
  /** The choices made on this page, by project folder; storage has the earlier ones. */
  readonly #chosen = signal<ReadonlyMap<string, boolean>>(new Map());

  shown(folder: string): boolean {
    return this.#chosen().get(folder) ?? read(folder);
  }

  toggle(folder: string): void {
    const shown = !this.shown(folder);
    this.#chosen.set(new Map(this.#chosen()).set(folder, shown));
    try {
      localStorage.setItem(KEY_PREFIX + folder, shown ? '1' : '0');
    } catch {
      // storage unavailable: keep the in-memory value
    }
  }
}

function read(folder: string): boolean {
  try {
    return localStorage.getItem(KEY_PREFIX + folder) !== '0';
  } catch {
    return true;
  }
}
