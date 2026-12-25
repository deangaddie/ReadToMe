import { signal } from '@app/core/signals';

/** The Book page's narrow layout starts below this page width: 700 px at the default text size. */
const NARROW_REM = 43.75;

/**
 * The structure tree as an overlay drawer on a narrow page (#652): whether the page is narrow, and
 * whether the drawer is open. Never saved, and apart from {@link TreeLayout}, the desktop's
 * remembered width and Show/Hide. The drawer starts closed, and widening the page closes it, so
 * narrowing again starts closed too.
 */
export class StructureDrawer {
  readonly #narrow = signal(false);
  readonly narrow = this.#narrow.asReadonly();
  readonly #open = signal(false);
  readonly open = this.#open.asReadonly();

  /** The page area was measured, in px beside the root font size; 0 (not laid out) changes nothing. */
  setPageWidth(width: number, rootFontSize: number): void {
    if (width === 0) return;
    this.#narrow.set(width < NARROW_REM * rootFontSize);
    if (!this.#narrow()) this.#open.set(false);
  }

  /** Opens the drawer; a wide page has none. */
  show(): void {
    if (this.#narrow()) this.#open.set(true);
  }

  close(): void {
    this.#open.set(false);
  }
}
