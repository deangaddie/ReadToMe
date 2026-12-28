import { toApiError } from '@app/api';
import { use } from '@app/core/services';
import type { WritableSignal } from '@app/core/signals';
import { ToastService } from '@app/ui/toast';
import { Preflight, type PreflightTask } from './preflight';

export interface EnqueueOptions {
  /** The caller's busy flag: set for the whole call, and a call while it is set does nothing. */
  busy: WritableSignal<boolean>;
  /** The preflight that must pass before anything is sent. */
  task: PreflightTask;
  /** What the toast counts, singular ("item", "paragraph"). */
  unit: string;
  /** The enqueue itself, sent once the preflight passes. */
  request: () => Promise<{ enqueued: number }>;
}

/** What a queue button's toast says of the count the host answered. */
export function queuedMessage(enqueued: number, unit: string): string {
  return enqueued === 0
    ? 'Nothing to queue'
    : `Queued ${enqueued} ${unit}${enqueued === 1 ? '' : 's'}`;
}

/**
 * Preflight → enqueue → toast, the one shape every queue button shares (the reader's Generate
 * audio and Retry, and its Attribute). Guards such as a missing project folder stay with the caller.
 * Never throws: a failure is a problem toast. True when something was queued.
 */
export async function enqueueWithPreflight({
  busy,
  task,
  unit,
  request,
}: EnqueueOptions): Promise<boolean> {
  const toast = use(ToastService);
  if (busy()) return false;
  busy.set(true);
  try {
    if (!(await use(Preflight).ensureReady(task))) return false;
    const { enqueued } = await request();
    toast.success(queuedMessage(enqueued, unit));
    return enqueued > 0;
  } catch (error) {
    toast.problem(toApiError(error).toProblem());
    return false;
  } finally {
    busy.set(false);
  }
}
