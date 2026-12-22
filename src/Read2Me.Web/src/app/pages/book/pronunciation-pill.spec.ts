import { afterEach, beforeEach, describe, expect, it } from 'bun:test';
import { render } from 'lit-html';
import { type PronunciationEntry, VIEWING_READ_ONLY } from '@app/api';
import { ActivityStore } from '@app/activity/activity-store';
import { override, resetServices } from '@app/core/services';
import { signal } from '@app/core/signals';
import { ConfirmService } from '@app/ui/dialogs';
import { FakeApi } from '../../../testing/fake-api';
import { FakeLive } from '../../../testing/fake-live';
import { markedText } from './pronunciation-marks';
import { PronunciationPanelState } from './pronunciation-panel-store';
import type { PronunciationPill } from './pronunciation-pill';
import './pronunciation-pill';

const HOLMES: PronunciationEntry = {
  id: 'holmes',
  writtenForm: 'Holmes',
  spokenForm: 'HOHMZ',
  matchCount: 1,
  itemCount: 1,
  withAudioCount: 0,
};

let host: HTMLElement;
let state: PronunciationPanelState;
let pill: PronunciationPill;

beforeEach(async () => {
  resetServices();
  new FakeApi().install();
  new FakeLive().install();
  override(ActivityStore, {
    drawerOpen: signal(false),
    closeDrawer: () => undefined,
  } as unknown as ActivityStore);
  override(ConfirmService, {
    confirm: async () => true,
  } as unknown as ConfirmService);
  state = new PronunciationPanelState(() => false);
  state.entries.set([HOLMES]);

  host = document.createElement('div');
  const text = document.createElement('span');
  text.dataset['itemText'] = 'i1';
  render(markedText('i1', 'Then Holmes met Watson.', []), text);
  host.append(text);
  pill = document.createElement('r2m-pronunciation-pill') as PronunciationPill;
  pill.state = state;
  pill.block = null;
  host.append(pill);
  document.body.append(host);
  await pill.rendered();
});

afterEach(() => {
  document.getSelection()?.removeAllRanges();
  host.remove();
  state.dispose();
});

/** Selects `text` in the item text, as a drag would, and lets the pill read it. */
async function select(text: string) {
  const node = [...host.querySelector('[data-item-text]')!.childNodes].find(
    (n): n is Text => n instanceof Text && n.data.includes(text),
  )!;
  const range = document.createRange();
  range.setStart(node, node.data.indexOf(text));
  range.setEnd(node, node.data.indexOf(text) + text.length);
  const selection = document.getSelection()!;
  selection.removeAllRanges();
  selection.addRange(range);
  pill.readSelection();
  await pill.rendered();
}

const button = () => pill.querySelector<HTMLButtonElement>('[data-action=pill]');

describe('the selection pill', () => {
  it('offers Add pronunciation for a selected word, and opens the panel editor pre-filled with it', async () => {
    await select('Watson');
    expect(button()!.textContent).toContain('Add pronunciation');

    button()!.click();
    await Promise.resolve();

    expect(state.open()).toBe(true);
    expect(state.session()).toMatchObject({
      entryId: null,
      forms: { writtenForm: 'Watson', spokenForm: 'Watson' },
      origin: { itemId: 'i1', offset: 16 },
    });
    expect(button()).toBeNull();
  });

  it('offers Edit pronunciation when the selection is already a written form', async () => {
    await select('Holmes');
    expect(button()!.textContent).toContain('Edit pronunciation');
    button()!.click();
    await Promise.resolve();
    expect(state.session()).toMatchObject({
      entryId: 'holmes',
      origin: { itemId: 'i1', offset: 5 },
    });
  });

  it('offers nothing while a step is viewed', async () => {
    pill.block = { reason: VIEWING_READ_ONLY };
    await select('Watson');
    expect(button()).toBeNull();
  });

  // Issue #638: a click in a closed <details>'s padding puts Firefox's caret in its UA shadow
  // tree, whose nodes reach page script as opaque objects: not a Node, and every property throws.
  it('offers nothing, without throwing, for a selection Firefox keeps in a UA shadow tree', async () => {
    await select('Watson');
    const opaque = new Proxy(
      {},
      {
        get: () => {
          throw new Error('Permission denied to access property');
        },
        getPrototypeOf: () => Object.prototype,
      },
    );
    const range = {
      commonAncestorContainer: opaque,
      startContainer: opaque,
      endContainer: opaque,
    } as unknown as Range;
    const real = document.getSelection.bind(document);
    document.getSelection = () =>
      ({ rangeCount: 1, getRangeAt: () => range }) as unknown as Selection;
    try {
      expect(() => pill.readSelection()).not.toThrow();
    } finally {
      document.getSelection = real;
    }
    await pill.rendered();
    expect(button()).toBeNull();
  });
});
