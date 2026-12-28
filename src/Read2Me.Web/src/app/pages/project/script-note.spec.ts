import { afterEach, describe, expect, it } from 'bun:test';
import type { ScriptChapter, ScriptFound } from '@app/api';
import { render } from 'lit-html';
import { foundSummary, scriptNote } from './script-note';

const chapter = (over: Partial<ScriptChapter> = {}): ScriptChapter => ({
  id: 'c1',
  title: 'SCENE',
  partTitle: 'FIRST ACT',
  speeches: 5,
  unattributed: 2,
  cues: 2,
  narratedDirections: 1,
  labels: [
    { label: 'JACK.', count: 3, speaker: 'Jack' },
    { label: 'Q.', count: 2, speaker: null },
  ],
  ...over,
});

const named = (...speakers: string[]) =>
  speakers.map((speaker) => ({ label: `${speaker}.`, count: 1, speaker }));

describe('foundSummary', () => {
  it.each<[string, ScriptFound, string]>([
    [
      'many',
      { chapters: [chapter({ speeches: 368, unattributed: 89, labels: named('A', 'B') })] },
      'Found a script in 1 chapter: 368 lines, 2 speakers named by the script, 89 lines left for attribution.',
    ],
    [
      'one of each',
      { chapters: [chapter({ speeches: 1, unattributed: 1, labels: named('A') })] },
      'Found a script in 1 chapter: 1 line, 1 speaker named by the script, 1 line left for attribution.',
    ],
    [
      'none left, a speaker of several chapters or labels counted once',
      {
        chapters: [
          chapter({ speeches: 2, unattributed: 0, labels: named('A', 'B') }),
          chapter({
            speeches: 3,
            unattributed: 0,
            labels: [...named('B', 'C'), { label: 'B:', count: 1, speaker: 'B' }],
          }),
        ],
      },
      'Found a script in 2 chapters: 5 lines, 3 speakers named by the script.',
    ],
    [
      'no name at all',
      {
        chapters: [
          chapter({
            speeches: 6,
            unattributed: 6,
            labels: [{ label: 'Q.', count: 6, speaker: null }],
          }),
        ],
      },
      'Found a script in 1 chapter: 6 lines, no speakers named by the script, 6 lines left for attribution.',
    ],
  ])('%s', (_, found, expected) => expect(foundSummary(found)).toBe(expected));
});

describe('scriptNote', () => {
  afterEach(() => document.body.replaceChildren());

  function mount(chapters: ScriptChapter[], open = true, exists = true) {
    const host = document.createElement('div');
    document.body.append(host);
    let toggles = 0;
    render(
      scriptNote({
        folder: 'the play',
        found: { chapters },
        chapterExists: () => exists,
        open,
        onToggle: () => toggles++,
      }),
      host,
    );
    return { host, toggles: () => toggles };
  }
  const text = (el: Element | null | undefined) => el?.textContent?.replace(/\s+/g, ' ').trim();
  const toggle = (host: Element) => host.querySelector<HTMLButtonElement>('.script-note__toggle')!;

  it('shows the summary alone until Show labels', () => {
    const { host, toggles } = mount([chapter()], false);
    expect(text(host)).toContain('Found a script in 1 chapter');
    expect(host.querySelector('table')).toBeNull();
    expect(text(toggle(host))).toBe('Show labels');
    expect(toggle(host).getAttribute('aria-expanded')).toBe('false');
    toggle(host).click();
    expect(toggles()).toBe(1);
  });

  it('lists each chapter’s labels, speakers and lines, and its directions', () => {
    const { host } = mount([
      chapter(),
      chapter({ id: 'c2', title: 'EPILOGUE', partTitle: null, cues: 1, narratedDirections: 0 }),
    ]);
    expect(text(toggle(host))).toBe('Hide labels');
    expect(toggle(host).getAttribute('aria-expanded')).toBe('true');
    expect([...host.querySelectorAll('h4')].map(text)).toEqual(['FIRST ACT · SCENE', 'EPILOGUE']);
    const rows = [...host.querySelector('table')!.querySelectorAll('tr')].map((r) =>
      [...r.children].map(text),
    );
    expect(rows).toEqual([
      ['Label', 'Speaker', 'Lines'],
      ['JACK.', 'Jack', '3'],
      ['Q.', 'Attribution works it out', '2'],
    ]);
    expect([...host.querySelectorAll('.script-note__directions')].map(text)).toEqual([
      '2 directions became delivery cues, 1 read by the narrator.',
      '1 direction became a delivery cue, 0 read by the narrator.',
    ]);
  });

  it('says nothing about directions in a chapter without any', () => {
    const { host } = mount([chapter({ cues: 0, narratedDirections: 0 })]);
    expect(host.querySelector('.script-note__directions')).toBeNull();
  });

  it('links the chapter in Speakers mode, or names it in plain text once it is gone', () => {
    const link = mount([chapter()]).host.querySelector('h4 a');
    expect(link?.getAttribute('href')).toBe('projects/the%20play/book?mode=speakers&chapter=c1');

    const { host } = mount([chapter({ title: null })], true, false);
    expect(host.querySelector('h4 a')).toBeNull();
    expect(text(host.querySelector('h4'))).toBe('FIRST ACT · Untitled chapter');
  });
});
