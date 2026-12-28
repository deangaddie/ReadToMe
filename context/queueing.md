# Queueing (shared)

Vocabulary common to the Character Queue and the Audio Queue. Each queue's own terms stay in its area file — [attribution.md](attribution.md) and [audio-pipeline.md](audio-pipeline.md).

Use these terms exactly in code, tests, and discussion.

- **Work queue** — what the Character Queue and the Audio Queue each are: an item is in it at most once (a new request may take the place of one it **supersedes**, as attribution does a **Delivery cue run**'s; the queue then ignores the old one, even in the worker's hands), it starts only through the Project activity gate, it runs each item's Disposition, and **Cancel all** stops the item in flight as well as dropping the waiting ones. The waiting ones leave at once, but the project stays busy until the Worker turn holding the item in flight has ended. Each queue adds only what is its own — the work, its apply product, and what it remembers about a finished item (the Audio Queue's audio version).
  _Avoid_: "gated work queue" — a Work queue meets two gates, the Project activity gate on the way in and its Processing gate (held while the watchdog recovers a provider) on the way out; name the one meant.

- **Worker turn** — a Work queue worker's hold on the work it has taken: from taking an item (and, on the Character Queue, everything drained with it) until that work has fully stopped and let go of its project. While a turn holds work for a project, that project is busy, even after Cancel all has cleared the queue ("Audio: stopping"). A turn that Cancel all cut loose no longer changes the queue: what it marks or settles afterwards is ignored, so it can't touch an item queued again since.
  _Avoid_: "in flight" for the whole turn ("in flight" is the item being worked; the turn lasts until its work has let go); "the processor returned" as the end (the work isn't over until it has let go of the project)

- **Queue outcome** — the marker a Work queue keeps on an item it settled without completing: `Failed` (abandoned) or `Unfinished` (work done, something left), with a reason. One kind shared by both queues; a completed item carries none.
  _Avoid_: a per-queue outcome type — the two queues' markers mean the same thing.

- **Work outcome** — how one unit of queued work ended, reduced to what a retry decision needs: `Ok`, `Failed`, `Unavailable` (provider down — the watchdog is recovering it), `Busy` (provider alive but not ready: a llama endpoint still loading its model, or an audio.cpp TTS endpoint still generating with another model after the client's 503 retries), plus a reason. Deliberately **narrow**: it says nothing about the *quality* of the work, only about how the provider behaved. Both queues report one, and both can produce `Busy`.
  A queue's own richer outcome carries a Work outcome rather than replacing it — an **Attribution outcome** keeps its answer and its Resolved/Unknown distinction, and the audio pipeline keeps its recorded path. Whether a paragraph is *finished* is still decided after apply, from the items, never from the Work outcome.
  _Avoid_: treating `Ok` as "complete" (an `Ok` attribution answer can still leave items unattributed); adding quality states (`Unknown`, `ParseFailed`) to it — `ParseFailed` and a missing LLM config are both `Failed` as far as the queue is concerned; confusing it with **Run outcome** (`LlmRunOutcome`), which is one LLM call's ending and sits a layer below.

- **Disposition** — the terminal transition a queue module executes for one item: `Complete`, `Unfinished`, `Failed`, `RetryOnce`, `RetryAfter`, `RetryAfterRestore`, `Regenerate` (the Audio Queue's answer to a Stale take: straight back on the queue, spending neither retry budget). It is a *value*, decided by a pure function (except `RetryAfterRestore`, which a processor reaches when the project's Restore refused the item's write) and run by the queue's `Apply(item, disposition)`. Total — every member executes, no arm throws. `Complete` and `Unfinished` both record a completion (both feed the rolling average); `Failed` records none.
  _Avoid_: a settle-kind enum shared by `Complete`/`Unfinished`/`Failed` — each case carries exactly its own data, so an elapsed figure on a `Failed` is not representable. Also avoid calling a `Disposition` an "outcome": an outcome is what the provider did, a disposition is what the queue does about it.

- **Plan** — the first phase's answer: `Now(Disposition)` or `ApplyFirst`. "Apply first" is not something the executor can run, so it lives here rather than as a sixth `Disposition` member. Both queues take `ApplyFirst` on a successful answer.
  _Avoid_: `Disposition?` with null meaning apply-first — it leaves the seam's most important branch unnamed.

- **Apply product** — what applying the work produced, and the only input the *second* phase reads: the count of still-unattributed items on the Character Queue, the recorded relative path on the Audio Queue. The two differ in kind, so phase 2 is per-queue (`CharacterDisposition.DecideApplied` / `AudioDisposition.DecideApplied`) while phase 1 is shared.
  _Avoid_: generalising it to "residual work" — the audio path has no residual figure and its product has nowhere else to ride.

- **Attempt state** — the two independent retry budgets a queued item carries: `Retries` (once-only, spent on `Unavailable` while the watchdog recovers) and `Busies` (unbounded with backoff, spent on `Busy`). It rides the work payload, so its lifetime is the message's — a fresh enqueue resets it, `CancelAll` drops it. Each disposition arm bumps exactly the counter its own decide arm reads, which is what keeps the two budgets independent.
  _Avoid_: a keyed store for attempt state (it needs an eviction rule on every terminal arm, or budgets leak into the next run of the same item); loose `bool Requeued` / `int LoadAttempts` fields with separate writers.
