import { afterEach, describe, expect, it } from 'bun:test';
import { html, render } from 'lit-html';
import type { ProjectSummary } from '@app/api';
import { placeholderGradient, projectCard, projectInitials } from './project-card';
import { hasDescription } from '../../testing/description';

const base: ProjectSummary = {
  folderName: 'pride-and-prejudice',
  title: 'Pride and Prejudice',
  author: 'Jane Austen',
  coverImage: null,
  audioItemTotal: 0,
  audioItemDone: 0,
  audioPercent: 0,
  series: null,
  fileType: 'Epub',
};

afterEach(() => document.body.replaceChildren());

function mount(project: ProjectSummary = base) {
  const host = document.createElement('div');
  document.body.append(host);
  const counts = { opened: 0, deleted: 0 };
  render(
    projectCard(project, { onOpen: () => counts.opened++, onDelete: () => counts.deleted++ }),
    host,
  );
  return { el: host, counts };
}

describe('projectCard()', () => {
  it('shows placeholder initials and "Not read in yet" when there is no cover or audio', () => {
    const { el } = mount();
    expect(el.querySelector('.r2m-project-card')?.getAttribute('data-folder')).toBe(
      'pride-and-prejudice',
    );
    expect(el.querySelector('.r2m-project-card__image')).toBeNull();
    expect(el.querySelector('.r2m-project-card__initials')?.textContent).toBe('PA');
    expect(el.querySelector('.r2m-project-card__unread')?.textContent?.trim()).toBe(
      'Not read in yet',
    );
    expect(el.textContent).toContain('Jane Austen');
  });

  it('shows the workspace cover and the audio progress bar', () => {
    const { el } = mount({
      ...base,
      coverImage: 'cover.png',
      audioItemTotal: 40,
      audioItemDone: 10,
      audioPercent: 25,
      series: null,
    });
    const img = el.querySelector<HTMLImageElement>('.r2m-project-card__image')!;
    expect(img.getAttribute('src')).toBe('/workspace/pride-and-prejudice/cover.png');
    expect(img.getAttribute('loading')).toBe('lazy');
    const bar = el.querySelector('.r2m-project-card__progress')!;
    expect(bar.getAttribute('aria-valuenow')).toBe('25');
    expect(el.querySelector<HTMLElement>('.r2m-project-card__fill')!.style.width).toBe('25%');
    expect(el.querySelector('.r2m-project-card__unread')).toBeNull();
  });

  it('calls onOpen from the cover and title, onDelete from the overflow menu', () => {
    const { el, counts } = mount();
    el.querySelector<HTMLButtonElement>('.r2m-project-card__cover')!.click();
    el.querySelector<HTMLButtonElement>('.r2m-project-card__title')!.click();
    expect(counts.opened).toBe(2);

    const more = el.querySelector<HTMLButtonElement>('.r2m-project-card__more')!;
    const menu = el.querySelector<HTMLElement>('[role=menu]')!;
    expect(more.getAttribute('popovertarget')).toBe(menu.id);
    expect(more.getAttribute('aria-label')).toBe('Actions for Pride and Prejudice');
    menu.querySelector<HTMLButtonElement>('.r2m-project-card__delete')!.click();
    expect(counts.deleted).toBe(1);
  });

  it('adds the series line, the cover badge and menu entries between Open and Delete', () => {
    const host = document.createElement('div');
    document.body.append(host);
    render(
      projectCard(base, {
        onOpen: () => undefined,
        onDelete: () => undefined,
        seriesLine: 'Austen · Book 2',
        badge: 'Book 2',
        menuEntries: html`<button role="menuitem" data-action="extra">Extra</button>`,
      }),
      host,
    );
    expect(host.querySelector('.r2m-project-card__series span:not(.r2m-icon)')?.textContent).toBe(
      'Austen · Book 2',
    );
    expect(host.querySelector('.r2m-project-card__badge')?.textContent).toBe('Book 2');
    expect(
      Array.from(host.querySelectorAll('[role=menuitem]'), (m) =>
        m.classList.contains('r2m-project-card__open')
          ? 'open'
          : m.classList.contains('r2m-project-card__delete')
            ? 'delete'
            : m.getAttribute('data-action'),
      ),
    ).toEqual(['open', 'extra', 'delete']);
  });

  it('adds no description to the series line, whose tooltip is its own text', () => {
    const host = document.createElement('div');
    render(
      projectCard(base, {
        onOpen: () => undefined,
        onDelete: () => undefined,
        seriesLine: 'Austen · Book 2',
      }),
      host,
    );
    const line = host.querySelector('.r2m-project-card__series')!;
    expect(line.getAttribute('data-tooltip')).toBe('Austen · Book 2');
    expect(hasDescription(host)).toBe(false);
  });

  it('derives initials and a stable gradient', () => {
    expect(projectInitials('the left hand of darkness')).toBe('TL');
    expect(projectInitials('  Dracula ')).toBe('D');
    expect(projectInitials('Emma (shelf test)')).toBe('ES');
    expect(projectInitials('1984')).toBe('1');
    expect(placeholderGradient('abc')).toBe(placeholderGradient('abc'));
    expect(placeholderGradient('abc')).not.toBe(placeholderGradient('abd'));
  });
});
