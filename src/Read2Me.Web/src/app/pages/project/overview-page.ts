import { html, nothing } from 'lit-html';
import { R2mElement, define } from '@app/core/element';
import { use } from '@app/core/services';
import { signal } from '@app/core/signals';
import { adoptStyles } from '@app/core/styles';
import { skeleton, statusChip } from '@app/ui/partials';
import { pipeline } from '@app/ui/pipeline';
import { helpPanel } from './help-panel';
import { type StepId, readOnlyPipeline } from './pipeline-steps';
import { ProjectStore } from './project-store';
import { scriptNote } from './script-note';
import { StepRunner } from './step-runner';
import './project-details-panel';
import overviewCss from './overview-page.css' with { type: 'text' };

adoptStyles(overviewCss);

/**
 * `/projects/{folder}` (design §6.2, guidance-primitives spec §3): the nine-step Pipeline stepper
 * beside the project card. The steps are the {@link ProjectStore}'s `pipeline`; row actions and
 * checkpoint pills go through the shell's {@link StepRunner}, as the next-step pill's do. A row's
 * `?` opens that step's help: in the right column in place of the details card when the main area
 * is wide, inside the row below 68.75em of it; both render and the CSS shows one. Reads the store
 * the project shell provides.
 */
export class OverviewPage extends R2mElement {
  private store!: ProjectStore;
  private runner!: StepRunner;

  /** The one step whose help is open, or null. */
  readonly helpOpen = signal<StepId | null>(null);
  /** The labels of the script that import found are listed. */
  private readonly labelsOpen = signal(false);

  protected override connected(): void {
    this.classList.add('overview');
    this.store = use(ProjectStore, this);
    this.runner = use(StepRunner, this);
  }

  protected template() {
    const detail = this.store.detail();
    const error = this.store.error();
    const block = this.store.block();
    const pipelineSteps = this.store.pipeline();
    // Viewing a History step: the rows still open pages, but nothing on them changes the project.
    const steps =
      pipelineSteps && block !== null ? readOnlyPipeline(pipelineSteps, block) : pipelineSteps;
    const author = detail?.author;
    const helpStep = steps?.find((s) => s.id === this.helpOpen()) ?? null;
    const found = detail?.scriptFound;
    const nodes = this.store.status()?.nodes ?? {};
    const labelsOpen = this.labelsOpen();
    const importNote = found
      ? scriptNote({
          folder: this.store.folder() ?? '',
          found,
          chapterExists: (id) => id in nodes,
          open: labelsOpen,
          onToggle: () => this.labelsOpen.set(!labelsOpen),
        })
      : null;
    const closeHelp = () => this.helpOpen.set(null);
    return html`
      <header class="r2m-page-header">
        <h1 class="r2m-page-header__title">${detail?.title ?? this.store.folder() ?? ''}</h1>
        ${author ? html`<p class="r2m-page-header__subtitle">${author}</p>` : nothing}
      </header>

      ${
        error
          ? statusChip({ status: 'error', label: `Project could not be loaded: ${error}` })
          : nothing
      }

      <div class="overview__body ${helpStep ? 'overview__body--help-open' : ''}">
        <section class="overview__pipeline" aria-label="Production pipeline">
          ${
            steps
              ? pipeline({
                  steps,
                  busyAction: this.runner.busy(),
                  helpOpen: this.helpOpen(),
                  onAct: (e) => void this.runner.act(e),
                  onCheckpoint: (e) => void this.runner.checkpoint(e),
                  onHelp: (id) => this.helpOpen.set(this.helpOpen() === id ? null : id),
                  renderHelp: (step) => helpPanel(step, closeHelp, 'inline'),
                  renderNote: (step) => (step.id === 'Import' ? importNote : null),
                })
              : this.store.loading()
                ? skeleton('Loading pipeline', 'overview__skeleton')
                : nothing
          }
        </section>
        <aside class="overview__details" aria-label="Project">
          ${helpStep ? helpPanel(helpStep, closeHelp, 'side') : nothing}
          <div class="overview__card"><r2m-project-details-panel></r2m-project-details-panel></div>
        </aside>
      </div>
    `;
  }
}
define('r2m-overview-page', OverviewPage);

declare global {
  interface HTMLElementTagNameMap {
    'r2m-overview-page': OverviewPage;
  }
}
