import { AttributionApi } from '@app/api';
import { use } from '@app/core/services';
import { type EnqueueOptions, enqueueWithPreflight } from '@app/shared/enqueue';
import { ATTRIBUTE_UNIT, type AttributeScope, enqueueAttribute } from './attribute';
import { AttributePrompt } from './attribute-dialog';

export interface AttributeRunOptions extends Pick<EnqueueOptions, 'busy' | 'after'> {
  folder: string;
  scope: AttributeScope;
  /** Import found a script in this book. */
  script: boolean;
}

/**
 * **Attribute…** from any of its buttons: the dialog over a scope, then the run it was answered
 * with. Busy starts with the answer, not with the dialog. True when something was queued.
 */
export async function runAttribute({
  folder,
  scope,
  script,
  ...enqueue
}: AttributeRunOptions): Promise<boolean> {
  const choice = await use(AttributePrompt).ask(folder, scope, script);
  if (choice === null) return false;
  const api = use(AttributionApi);
  return enqueueWithPreflight({
    ...enqueue,
    task: 'attribution',
    unit: ATTRIBUTE_UNIT[choice],
    request: () => enqueueAttribute(api, folder, scope, choice),
  });
}
