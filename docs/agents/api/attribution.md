# Discover characters, attribute dialog

```bash
curl -s -X POST http://localhost:5000/api/projects/{folder}/characters/discover
# thin or wrong cast? re-run with the model's thinking phase on (slower, better recall):
curl -s -X POST 'http://localhost:5000/api/projects/{folder}/characters/discover?thinking=true'
# review the rows, then persist the ones you keep:
curl -s -X POST http://localhost:5000/api/projects/{folder}/characters/discover/apply \
  -H 'content-type: application/json' \
  -d '[ { "name": "Alice", "aliases": ["Al"] } ]'
# each discovered row carries existingCharacterId when it resolves onto a roster character (by name
# or alias); collisions lists names two characters would share once every row is applied.

# queue attribution per chapter (or part/volume):
curl -s -X POST http://localhost:5000/api/projects/{folder}/attribution/enqueue \
  -H 'content-type: application/json' \
  -d '{ "level": "Chapter", "nodeId": "<chapterId>", "unprocessedOnly": true }'
# or an explicit selection (ids without dialog are ignored; enqueued = what was queued):
curl -s -X POST http://localhost:5000/api/projects/{folder}/attribution/enqueue-paragraphs \
  -H 'content-type: application/json' \
  -d '{ "paragraphIds": ["<paragraphId>", "<paragraphId>"] }'
# the Character paragraphs under a node with their chapter/part/volume ids
# (what a selection holds); unprocessedOnly=true keeps those still unattributed:
curl -s 'http://localhost:5000/api/projects/{folder}/nodes/Chapter/{chapterId}/paragraph-ids?unprocessedOnly=true'
# poll /api/attribution/queue; per-paragraph queue state (status + failure/unknown outcome):
curl -s http://localhost:5000/api/projects/{folder}/attribution/paragraphs/{paragraphId}
# forget a paragraph's Failed/Unfinished outcome (204):
curl -s -X DELETE http://localhost:5000/api/projects/{folder}/attribution/paragraphs/{paragraphId}/outcome
# cancel everything queued (204); dismiss retires the finished run's throughput summary in the UI (204, idempotent):
curl -s -X POST http://localhost:5000/api/attribution/cancel
curl -s -X POST http://localhost:5000/api/attribution/dismiss
# the attribution itself is per item — read it off the paragraph's items:
curl -s http://localhost:5000/api/projects/{folder}/nodes/Chapter/{chapterId}/children
# the cast page's reads: every character as a roster row (narrator first; lineCount, voiceCount,
# readyVoiceCount, isNarrator = the seed row, narratesBook = the linked narrator), a character's
# lines in book order, and a line's surrounding paragraphs (before/after each 0..10, default 3/2;
# 404 when the paragraph is not in the chapter) with the speaker name per item:
curl -s http://localhost:5000/api/projects/{folder}/characters/summary
curl -s http://localhost:5000/api/projects/{folder}/characters            # the plain roster: id, name, aliases
curl -s http://localhost:5000/api/projects/{folder}/characters/{characterId}/lines
curl -s 'http://localhost:5000/api/projects/{folder}/paragraphs/{paragraphId}/context?chapterId={chapterId}&before=3&after=2'
```

Script lines whose `scriptLabel` is not a name (`Q.`, `A.`, `HE:`) are worked out once per
**exchange** (`context/attribution.md`), before the rest of the chapter. That answer gives only the
speakers; each line's cue is asked for afterwards. To fix one that came back unknown, assign one line
and enqueue with `unprocessedOnly` again: the exchange's other unattributed lines with that label
take the same speaker without an LLM request.

A line is asked **only for its delivery cue** when its speaker is protected, or when its exchange has
just been worked out. A line with a protected cue isn't asked for one. These questions come last in a
run, one LLM request per line, and use the attribution chain's first step only. An answer that can't be used
is asked for once more; then the paragraph shows **Failed**, the line keeps its speaker, and
`cueAsked` stays false, so a later run takes it again.

`attribution/enqueue` with `unprocessedOnly: true` takes the paragraphs with an unattributed line and
those with a script line waiting for its cue: a `scriptLabel`, a speaker other than the narrator, no
cue, never asked. `paragraph-ids?unprocessedOnly=true` keeps only the unattributed ones. `/status`
counts the waiting lines as `waitingCues` ([projects.md](projects.md)).

## Delivery cue run

A **delivery cue run** (`context/attribution.md`) writes delivery cues for lines that already have a
speaker, in any book, and never changes a speaker. It asks the cue-only question above and uses the
Character Queue, so progress, cancel and per-paragraph outcomes are the attribution ones.

```bash
# what a run would do: a node, a selection ({ "paragraphIds": [...] }) or the whole book ({}):
curl -s -X POST http://localhost:5000/api/projects/{folder}/attribution/cues/preview \
  -H 'content-type: application/json' -d '{ "level": "Chapter", "nodeId": "<chapterId>" }'
# → { "unattributed": 3, "lines": 40, "skippedNoSpeaker": 3, "linesWithAudio": 12 }
curl -s -X POST http://localhost:5000/api/projects/{folder}/attribution/cues/enqueue \
  -H 'content-type: application/json' -d '{ "level": "Chapter", "nodeId": "<chapterId>" }'
# → 202 { "lines": 40, "skippedNoSpeaker": 3 }
curl -s -X POST http://localhost:5000/api/projects/{folder}/attribution/cues/enqueue-paragraphs \
  -H 'content-type: application/json' -d '{ "paragraphIds": ["<paragraphId>"] }'
```

- **From a node** it takes the lines with a speaker, no cue, and never asked (`cueAsked` false). For the
  whole book, enqueue every volume. **From a selection** it takes every line with a speaker, even one
  with a cue or already answered "plain". Never taken: a protected cue, a narrator's line, a line with
  no speaker.
- All counts are **lines**, not paragraphs. `unattributed` is every line of the scope with no speaker.
- A paragraph already queued for attribution, or for the same cues, is left alone: its lines are in
  neither `lines` nor `skippedNoSpeaker`, in the preview too. An attribution enqueue replaces a cue
  request for the same paragraph, even one being asked about, and a selection's cue request replaces a node's.
- A changed cue discards the line's audio and its review, as a cue typed by hand does; the same cue
  keeps them. "Plain" clears the cue. Every answered line gets `cueAsked: true`.
- An answer is dropped when its line's text, speaker or cue changed, or its cue became protected,
  while the question was out. That line stays never asked, unless it had been asked before.
- The enqueues are refused as the attribution ones are: 409 with `activity` `restoring` or `deleting`.
  With no line to queue they answer 202 with `lines` 0.

## Fixing speakers by hand

Manual fixes go through the generic commands endpoint ([book-commands.md](book-commands.md)), e.g.
`SetParagraphCharacter`, or `SetParagraphsCharacter` for a whole selection — preview what it
would write first:

```bash
curl -s -X POST http://localhost:5000/api/projects/{folder}/characters/bulk-assign-preview \
  -H 'content-type: application/json' -d '{ "paragraphIds": ["<paragraphId>"] }'
```

A book that marks speech without quote marks (a transcript's `Q. …` / `A. …` paragraphs) imports
as narration, which attribution skips and bulk assign never writes. `ReleaseNarration` clears the
narrator stamp, and the audio, from every item of a scope's released paragraphs, leaving them
unattributed dialog. `scope` is `Part`, `Chapter` or `Paragraph` — there is no whole-book scope.

- **`Part` / `Chapter`** release only the **narration-only paragraphs** (no dialog item at all) that
  carry a **speech marker** repeated in at least 5 narration-only paragraphs of their own chapter:
  an initial prefix (`Q.`, `A:`), a name prefix naming a Character or alias of the book
  (`Darcy:`), or em-dash speech (`—What is it?— she asked.`). The real narration around a
  transcript keeps the narrator. Each chapter of a Part is judged by its own markers. The
  thresholds are fixed; there is no unfiltered Chapter/Part release (ADR 0015).
- **`Paragraph`** is unfiltered: it releases that narration-only paragraph whatever its text says —
  the escape hatch for a line the filter misses.

Speech tags inside quoted paragraphs stay narration at every scope. Preview it first with the same
`{ scope, nodeId }`:

```bash
curl -s -X POST http://localhost:5000/api/projects/{folder}/narration/release-preview \
  -H 'content-type: application/json' -d '{ "scope": "Chapter", "nodeId": "<chapterId>" }'
curl -s -X POST http://localhost:5000/api/projects/{folder}/commands \
  -H 'content-type: application/json' -d '{ "type": "ReleaseNarration", "scope": "Chapter", "nodeId": "<chapterId>" }'
```

`paragraphs` is what the release would write and `itemsWithAudio` the audio it would discard.
`speechMarkers` names the markers that passed (e.g. `A.` and `Q.`, 36 paragraphs each), keyed as written (`Q.` and `Q:` are separate;
em-dash speech is `—…—`), each with the released paragraphs it covers summed across a Part's
chapters, ordered by count descending, then marker. It is empty for a `Paragraph` scope and when
nothing passes.

Released paragraphs are Character paragraphs from then on: `paragraph-ids` lists them,
`SetParagraphsCharacter` stamps them, and `attribution/enqueue` (which the release never calls)
sends them to the LLM. Nothing to release — including a Chapter or Part where nothing passes the
filter — is a no-op with no revision, so a second release is harmless. `SetParagraphsCharacter`
with the narrator's id undoes it.

A speaker the roster does not have yet is created and assigned in one request with
`CreateCharacterAndAssign`: `name` (trimmed) plus exactly one of `itemId` (as `SetItemCharacter`),
`paragraphId` (as `SetParagraphCharacter`) or `paragraphIds` (as `SetParagraphsCharacter`). Like
`CreateCharacter` it is idempotent by name — a name or alias the roster already answers to is
assigned, not doubled — and it answers that character's id:

```bash
curl -s -X POST http://localhost:5000/api/projects/{folder}/commands \
  -H 'content-type: application/json' \
  -d '{ "type": "CreateCharacterAndAssign", "name": "Jane Bennet", "paragraphIds": ["<id>", "<id>"] }'
```

Unlike the single-step speaker commands it rejects rather than no-ops: a blank name, no target or
more than one, or an empty `paragraphIds` is **422** with nothing written; an unknown target is
**422** too, though the character has been created by then.
