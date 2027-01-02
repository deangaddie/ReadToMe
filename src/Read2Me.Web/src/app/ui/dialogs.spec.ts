import { afterEach, describe, expect, it } from 'bun:test';
import { override, resetServices } from '@app/core/services';
import {
  ConfirmService,
  type PermanentChange,
  PromptService,
  type ConfirmOptions,
  type TextPromptOptions,
  confirmPermanent,
  permanentConfirmOptions,
} from './dialogs';

// The services open a real <dialog>; happy-dom's showModal only flips `open`, so Escape, the focus
// trap and real focus are left to E2E; specs check only which button carries [autofocus].
async function openConfirm(options: ConfirmOptions) {
  const result = new ConfirmService().confirm(options);
  const dialog = document.querySelector('r2m-confirm-dialog')!;
  await dialog.rendered();
  return { result, dialog };
}

async function openPrompt(options: TextPromptOptions) {
  const result = new PromptService().text(options);
  const dialog = document.querySelector('r2m-text-prompt-dialog')!;
  await dialog.rendered();
  const input = dialog.querySelector<HTMLInputElement | HTMLTextAreaElement>(
    '.r2m-text-prompt-dialog__input',
  )!;
  const type = async (value: string) => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await dialog.rendered();
  };
  const confirm = dialog.querySelector<HTMLButtonElement>('.r2m-text-prompt-dialog__confirm')!;
  return { result, dialog, input, type, confirm };
}

afterEach(() => document.body.replaceChildren());

describe('ConfirmService', () => {
  it('shows the title and message with OK / Cancel by default', async () => {
    const { dialog } = await openConfirm({ title: 'Reread?', message: 'This replaces the audio.' });
    expect(dialog.querySelector('.r2m-dialog__title')?.textContent).toBe('Reread?');
    expect(dialog.querySelector('.r2m-confirm-dialog__message')?.textContent).toBe(
      'This replaces the audio.',
    );
    expect(dialog.querySelector('.r2m-confirm-dialog__confirm')?.textContent?.trim()).toBe('OK');
    expect(dialog.querySelector('.r2m-confirm-dialog__cancel')?.textContent?.trim()).toBe('Cancel');
  });

  it('resolves true on the confirm button and closes', async () => {
    const { result, dialog } = await openConfirm({ title: 't', message: 'm' });
    dialog.querySelector<HTMLButtonElement>('.r2m-confirm-dialog__confirm')!.click();
    expect(await result).toBe(true);
    expect(document.querySelector('dialog')).toBeNull();
  });

  it('resolves false on Cancel', async () => {
    const { result, dialog } = await openConfirm({ title: 't', message: 'm' });
    dialog.querySelector<HTMLButtonElement>('.r2m-confirm-dialog__cancel')!.click();
    expect(await result).toBe(false);
  });

  it('resolves false when the dialog is dismissed', async () => {
    const { result } = await openConfirm({ title: 't', message: 'm' });
    document.querySelector('dialog')!.close();
    expect(await result).toBe(false);
  });

  it('a destructive confirm is a danger button with a delete icon, labelled Delete', async () => {
    const { dialog } = await openConfirm({ title: 't', message: 'm', destructive: true });
    const confirm = dialog.querySelector('.r2m-confirm-dialog__confirm')!;
    expect(confirm.classList.contains('r2m-button--danger')).toBe(true);
    expect(confirm.querySelector('.r2m-icon')?.textContent).toBe('delete_forever');
    expect(confirm.textContent).toContain('Delete');
  });

  it('a non-destructive confirm autofocuses its confirm button', async () => {
    const { dialog } = await openConfirm({ title: 't', message: 'm' });
    expect(dialog.querySelector('.r2m-confirm-dialog__confirm')!.hasAttribute('autofocus')).toBe(
      true,
    );
    expect(dialog.querySelector('.r2m-confirm-dialog__cancel')!.hasAttribute('autofocus')).toBe(
      false,
    );
  });

  it('a destructive confirm autofocuses Cancel, so an Enter at once keeps the thing', async () => {
    const { dialog } = await openConfirm({ title: 't', message: 'm', destructive: true });
    expect(dialog.querySelector('.r2m-confirm-dialog__cancel')!.hasAttribute('autofocus')).toBe(
      true,
    );
    expect(dialog.querySelector('.r2m-confirm-dialog__confirm')!.hasAttribute('autofocus')).toBe(
      false,
    );
  });

  it('uses the given labels', async () => {
    const { dialog } = await openConfirm({
      title: 't',
      message: 'm',
      confirmLabel: 'Discard',
      cancelLabel: 'Keep editing',
      destructive: true,
    });
    expect(dialog.querySelector('.r2m-confirm-dialog__confirm')?.textContent).toContain('Discard');
    expect(dialog.querySelector('.r2m-confirm-dialog__cancel')?.textContent?.trim()).toBe(
      'Keep editing',
    );
  });
});

describe('confirmPermanent (guidance-primitives 13)', () => {
  const change: PermanentChange = {
    action: 'Add pauses',
    scope: 'Inserts a pause between paragraphs and at the end of every chapter (3 chapters).',
    cost: 'Removing them later means deleting each one.',
    destructive: false,
  };

  afterEach(() => resetServices());

  it('maps the change onto the confirm: question title, scope then cost, the verb on the button', () => {
    expect(permanentConfirmOptions(change)).toEqual({
      title: 'Add pauses?',
      message:
        'Inserts a pause between paragraphs and at the end of every chapter (3 chapters). Removing them later means deleting each one.',
      confirmLabel: 'Add pauses',
      destructive: false,
    });
    expect(permanentConfirmOptions({ ...change, destructive: true }).destructive).toBe(true);
  });

  it('null needs no confirm and resolves true without a dialog', async () => {
    const asked: ConfirmOptions[] = [];
    override(ConfirmService, {
      confirm: async (o: ConfirmOptions) => {
        asked.push(o);
        return false;
      },
    } as unknown as ConfirmService);
    expect(await confirmPermanent(null)).toBe(true);
    expect(asked).toEqual([]);
  });

  it('a change goes through ConfirmService and answers what the user chose', async () => {
    const asked: ConfirmOptions[] = [];
    override(ConfirmService, {
      confirm: async (o: ConfirmOptions) => {
        asked.push(o);
        return false;
      },
    } as unknown as ConfirmService);
    expect(await confirmPermanent(change)).toBe(false);
    expect(asked).toEqual([permanentConfirmOptions(change)]);
  });
});

describe('PromptService', () => {
  it('starts with the initial text and resolves the trimmed value', async () => {
    const { result, input, type, confirm } = await openPrompt({
      title: 'Rename',
      label: 'Name',
      initial: 'Elizabeth',
    });
    expect(input.value).toBe('Elizabeth');
    expect(document.querySelector('.r2m-field__label')?.textContent).toBe('Name');
    await type('  Elizabeth Bennet ');
    confirm.click();
    expect(await result).toBe('Elizabeth Bennet');
  });

  it('resolves null on Cancel', async () => {
    const { result, dialog } = await openPrompt({ title: 'Rename', initial: 'x' });
    dialog.querySelector<HTMLButtonElement>('.r2m-text-prompt-dialog__cancel')!.click();
    expect(await result).toBeNull();
  });

  it('resolves null when the dialog is dismissed', async () => {
    const { result } = await openPrompt({ title: 'Rename' });
    document.querySelector('dialog')!.close();
    expect(await result).toBeNull();
  });

  it('is a form: the confirm submits it, Cancel does not', async () => {
    const { result, dialog, type, confirm } = await openPrompt({ title: 'Rename' });
    const form = dialog.querySelector('form')!;
    expect(confirm.closest('form')).toBe(form);
    expect(confirm.type).toBe('submit');
    expect(dialog.querySelector<HTMLButtonElement>('.r2m-text-prompt-dialog__cancel')!.type).toBe(
      'button',
    );
    await type('Jane');
    form.requestSubmit();
    expect(await result).toBe('Jane');
  });

  it('a required prompt keeps its confirm enabled; submitting it blank shows the error and focuses the field', async () => {
    const { dialog, input, type, confirm } = await openPrompt({
      title: 'Name it',
      label: 'Name',
      required: true,
    });
    expect(confirm.disabled).toBe(false);
    await type('   ');
    expect(dialog.querySelector('.r2m-field__error')).toBeNull();

    confirm.click();
    await dialog.rendered();
    const error = dialog.querySelector('.r2m-field__error')!;
    expect(error.textContent).toBe('Name is required');
    expect(input.getAttribute('aria-invalid')).toBe('true');
    expect(input.getAttribute('aria-describedby')).toBe(error.id);
    expect(document.activeElement).toBe(input);
    expect(document.querySelector('dialog')).not.toBeNull();

    await type('Wickham');
    expect(dialog.querySelector('.r2m-field__error')).toBeNull();
    expect(input.getAttribute('aria-invalid')).toBe('false');
  });

  it('a required prompt shows its error on blur, not while typing', async () => {
    const { dialog, input, type } = await openPrompt({
      title: 'Name it',
      label: 'Name',
      required: true,
      initial: 'Lydia',
    });
    await type('');
    expect(dialog.querySelector('.r2m-field__error')).toBeNull();
    input.dispatchEvent(new Event('blur'));
    await dialog.rendered();
    expect(dialog.querySelector('.r2m-field__error')?.textContent).toBe('Name is required');
  });

  it('the error replaces the hint as the description', async () => {
    const { dialog, input, confirm } = await openPrompt({
      title: 'Name it',
      label: 'Name',
      required: true,
      hint: 'Shown on the cast page.',
    });
    expect(input.getAttribute('aria-describedby')).toBe(
      dialog.querySelector('.r2m-field__hint')!.id,
    );
    confirm.click();
    await dialog.rendered();
    expect(dialog.querySelector('.r2m-field__hint')).toBeNull();
    expect(input.getAttribute('aria-describedby')).toBe(
      dialog.querySelector('.r2m-field__error')!.id,
    );
  });

  it('a hint shows under the field and describes the input', async () => {
    const { input } = await openPrompt({ title: 'Cue', hint: 'Leave it empty to remove it.' });
    const hint = document.querySelector('.r2m-field__hint')!;
    expect(hint.textContent).toBe('Leave it empty to remove it.');
    expect(input.getAttribute('aria-describedby')).toBe(hint.id);
  });

  it('no hint, no hint element', async () => {
    const { input } = await openPrompt({ title: 'Rename' });
    expect(document.querySelector('.r2m-field__hint')).toBeNull();
    expect(input.hasAttribute('aria-describedby')).toBe(false);
  });

  it('a multiline prompt uses a textarea with the placeholder and confirm label', async () => {
    const { input, confirm } = await openPrompt({
      title: 'Hint',
      multiline: true,
      placeholder: 'What should change?',
      confirmLabel: 'Retry',
    });
    expect(input.localName).toBe('textarea');
    expect(input.getAttribute('placeholder')).toBe('What should change?');
    expect(confirm.textContent?.trim()).toBe('Retry');
  });
});
