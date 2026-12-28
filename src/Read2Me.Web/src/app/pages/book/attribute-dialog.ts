import { html } from 'lit-html';
import { AttributionApi, type CuePreviewDto, toApiError } from '@app/api';
import { openDialog } from '@app/core/dialog';
import { R2mElement, define } from '@app/core/element';
import { use } from '@app/core/services';
import { signal } from '@app/core/signals';
import { adoptStyles } from '@app/core/styles';
import { icon } from '@app/ui/partials';
import { ToastService } from '@app/ui/toast';
import {
  type AttributeChoice,
  type AttributeScope,
  attributeTitle,
  cuesNote,
  previewRequest,
  speakersNote,
  startingChoice,
} from './attribute';
import attributeCss from './attribute-dialog.css' with { type: 'text' };

adoptStyles(attributeCss);

export interface AttributeDialogData {
  scope: AttributeScope;
  preview: CuePreviewDto;
  /** Import found a script in this book. */
  script: boolean;
}

/**
 * **Attribute…** (#700): speakers and delivery cues, or delivery cues only, over one scope. It says
 * what each would replace or discard, so it is its own permanent-change confirm. Closes with the
 * choice, or null on Cancel.
 */
export class AttributeDialog extends R2mElement {
  data!: AttributeDialogData;
  readonly #choice = signal<AttributeChoice>('speakers');

  protected override connected(): void {
    this.#choice.set(startingChoice(this.data.preview));
  }

  protected template() {
    const { scope, preview, script } = this.data;
    const choice = (value: AttributeChoice, label: string, note: string) =>
      html`<label class="r2m-radio attribute__choice">
        <input
          type="radio"
          name="attribute-choice"
          .value=${value}
          .checked=${this.#choice() === value}
          aria-describedby="attribute-note-${value}"
          aria-label=${label}
          @change=${() => this.#choice.set(value)}
        />
        <span
          >${label}<span class="attribute__note" id="attribute-note-${value}">${note}</span></span
        >
      </label>`;
    return html`
      <h2 class="r2m-dialog__title">${attributeTitle(scope)}</h2>
      <form novalidate @submit=${(e: SubmitEvent) => this.#submit(e)}>
        <div class="r2m-dialog__content">
          <fieldset
            class="r2m-radio-group attribute__choices"
            role="radiogroup"
            aria-label="What to work out"
          >
            ${choice('speakers', 'Speakers and delivery cues', speakersNote(scope, preview, script))}
            ${choice('cues', 'Delivery cues only', cuesNote(scope, preview))}
          </fieldset>
        </div>
        <div class="r2m-dialog__actions">
          <button
            type="button"
            class="r2m-button"
            data-action="cancel"
            @click=${() => this.emit('r2m-close', null)}
          >
            Cancel
          </button>
          <button
            type="submit"
            autofocus
            class="r2m-button r2m-button--filled"
            data-action="start-attribute"
          >
            ${icon('auto_awesome')} Start
          </button>
        </div>
      </form>
    `;
  }

  #submit(e: SubmitEvent): void {
    e.preventDefault();
    this.emit('r2m-close', this.#choice());
  }
}
define('r2m-attribute-dialog', AttributeDialog);

/** Reads what a run over a scope would do, then asks which one. */
export class AttributePrompt {
  private readonly api = use(AttributionApi);
  private readonly toast = use(ToastService);
  private asking = false;

  /**
   * The choice, or null: cancelled, already asking, or the preview failed (a problem toast). There
   * is no dialog without the preview, because its numbers are the only warning.
   */
  async ask(
    folder: string,
    scope: AttributeScope,
    script: boolean,
  ): Promise<AttributeChoice | null> {
    if (this.asking) return null;
    this.asking = true;
    try {
      const preview = await this.api.previewCues(folder, previewRequest(scope));
      const dialog = document.createElement('r2m-attribute-dialog');
      dialog.data = { scope, preview, script };
      return (await openDialog<AttributeChoice | null>(dialog)) ?? null;
    } catch (error) {
      this.toast.problem(toApiError(error).toProblem());
      return null;
    } finally {
      this.asking = false;
    }
  }
}

declare global {
  interface HTMLElementTagNameMap {
    'r2m-attribute-dialog': AttributeDialog;
  }
}
