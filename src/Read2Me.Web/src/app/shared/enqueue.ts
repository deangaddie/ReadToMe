import { toApiError } from '@app/api';
import { use } from '@app/core/services';
import { ToastService } from '@app/ui/toast';
import { Preflight, type PreflightTask } from './preflight';

/** The caller's busy state: a boolean signal, or a view of a richer one. */
export interface BusyFlag {
  (): boolean;
  set(on: boolean): void;
}

export interface EnqueueOptions {
  /** The caller's busy flag: set for the whole call, and a call while it is set does nothing. */
  busy: BusyFlag;
  /** The preflight that must pass before anything is sent. */
  task: PreflightTask;
  /** What the toast counts, singular ("item", "paragraph"). */
  unit: string;
  /** The enqueue itself, sent once the preflight passes. */
  request: () => Promise<{ enqueued: number }>;
  /** What follows the toast while still busy, however many were queued: a refetch. */
  after?: () => Promise<void>;
}

/** What a queue button's toast says of the count the host answered. */
export function queuedMessage(enqueued: number, unit: string): string {
  return enqueued === 0
    ? 'Nothing to queue'
    : `Queued ${enqueued} ${unit}${enqueued === 1 ? '' : 's'}`;
}

/**
 * One enqueue per node, each awaited before the next: the queue works in arrival order, so
 * parallel requests could start volume 3 before volume 1. Answers the total.
 */
export async function enqueueInOrder<T>(
  nodes: readonly T[],
  enqueue: (node: T) => Promise<number>,
): Promise<{ enqueued: number }> {
  let enqueued = 0;
  for (const node of nodes) enqueued += await enqueue(node);
  return { enqueued };
}

/**
 * Preflight → enqueue → toast, the one shape every queue button shares (Generate audio, Retry and
 * Attribute…, in the reader and on the Overview). Guards such as a missing project folder stay with
 * the caller.
 * Never throws: a failure is a problem toast. True when something was queued.
 */
export async function enqueueWithPreflight({
  busy,
  task,
  unit,
  request,
  after,
}: EnqueueOptions): Promise<boolean> {
  const toast = use(ToastService);
  if (busy()) return false;
  busy.set(true);
  try {
    if (!(await use(Preflight).ensureReady(task))) return false;
    const { enqueued } = await request();
    toast.success(queuedMessage(enqueued, unit));
    await after?.();
    return enqueued > 0;
  } catch (error) {
    toast.problem(toApiError(error).toProblem());
    return false;
  } finally {
    busy.set(false);
  }
}
