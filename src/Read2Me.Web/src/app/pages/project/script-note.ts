import type { ScriptChapter, ScriptFound } from '@app/api';
import { html, nothing } from 'lit-html';
import { icon } from '@app/ui/partials';
import { bookLink } from '../book/book-address';

const LABELS_ID = 'script-note-labels';

function count(n: number, one: string, many = `${one}s`): string {
  return `${n} ${n === 1 ? one : many}`;
}

/** The Import row's one sentence on the script an import found, from the counts stored back then. */
export function foundSummary({ chapters }: ScriptFound): string {
  const total = (of: (c: ScriptChapter) => number) => chapters.reduce((n, c) => n + of(c), 0);
  const speakers = new Set(
    chapters.flatMap((c) => c.labels.map((l) => l.speaker).filter((s) => s !== null)),
  ).size;
  const left = total((c) => c.unattributed);
  const parts = [
    count(
      total((c) => c.speeches),
      'line',
    ),
    `${speakers === 0 ? 'no speakers' : count(speakers, 'speaker')} named by the script`,
    ...(left > 0 ? [`${count(left, 'line')} left for attribution`] : []),
  ];
  return `Found a script in ${count(chapters.length, 'chapter')}: ${parts.join(', ')}.`;
}

/**
 * What import found, on the Overview's Import row (#699): the summary and, once opened, each
 * chapter's labels with their speakers and lines. `chapterExists` says whether the book still has a
 * chapter, which decides if its name is a link.
 */
export function scriptNote(options: {
  folder: string;
  found: ScriptFound;
  chapterExists: (id: string) => boolean;
  open: boolean;
  onToggle: () => void;
}) {
  const { folder, found, chapterExists, open, onToggle } = options;
  const chapter = (c: ScriptChapter) => {
    const name = [c.partTitle, c.title || 'Untitled chapter'].filter(Boolean).join(' · ');
    return html`<section class="script-note__chapter">
      <h4 class="script-note__name">
        ${
          chapterExists(c.id)
            ? html`<a href=${bookLink(folder, { mode: 'speakers', chapter: c.id })}>${name}</a>`
            : name
        }
      </h4>
      <table class="script-note__table" aria-label="Labels in ${name}">
        <thead>
          <tr>
            <th scope="col">Label</th>
            <th scope="col">Speaker</th>
            <th scope="col">Lines</th>
          </tr>
        </thead>
        <tbody>
          ${c.labels.map(
            (l) =>
              html`<tr>
                <td>${l.label}</td>
                <td class=${l.speaker === null ? 'script-note__open' : ''}>
                  ${l.speaker ?? 'Attribution works it out'}
                </td>
                <td>${l.count}</td>
              </tr>`,
          )}
        </tbody>
      </table>
      ${
        c.cues + c.narratedDirections > 0
          ? html`<p class="script-note__directions">
              ${count(c.cues, 'direction became a delivery cue', 'directions became delivery cues')},
              ${c.narratedDirections} read by the narrator.
            </p>`
          : nothing
      }
    </section>`;
  };
  return html`<div class="script-note">
    <div class="script-note__head">
      ${icon('info')}<span>${foundSummary(found)}</span>
      <button
        type="button"
        class="r2m-button script-note__toggle"
        aria-expanded=${open ? 'true' : 'false'}
        aria-controls=${open ? LABELS_ID : nothing}
        @click=${onToggle}
      >
        ${open ? 'Hide labels' : 'Show labels'}
      </button>
    </div>
    ${open ? html`<div id=${LABELS_ID}>${found.chapters.map(chapter)}</div>` : nothing}
  </div>`;
}
