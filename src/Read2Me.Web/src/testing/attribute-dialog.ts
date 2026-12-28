import type { AttributeChoice } from '@app/pages/book/attribute';
import { settle } from './fake-navigation';

/** The open Attribute… dialog's title, or null when none is open. */
export function attributeDialogTitle(): string | null {
  const title = document.querySelector('r2m-attribute-dialog .r2m-dialog__title');
  return title?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
}

/** Answers the open Attribute… dialog: starts `choice`, or cancels for null. */
export async function answerAttribute(choice: AttributeChoice | null): Promise<void> {
  await settle();
  const dialog = document.querySelector('r2m-attribute-dialog');
  if (!dialog) throw new Error('the Attribute… dialog is not open');
  if (choice !== null) {
    const radio = dialog.querySelector<HTMLInputElement>(`input[value=${choice}]`)!;
    radio.checked = true;
    radio.dispatchEvent(new Event('change'));
  }
  const action = choice === null ? 'cancel' : 'start-attribute';
  dialog.querySelector<HTMLButtonElement>(`[data-action=${action}]`)!.click();
  // The preflight, one enqueue per volume, then what follows them.
  for (let i = 0; i < 4; i++) await settle();
}
