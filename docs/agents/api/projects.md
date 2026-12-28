# Create a project and import the book

```bash
curl -s -X POST http://localhost:5000/api/projects \
  -F title="My Book" -F bookTitle="My Book" -F author="A. Author" \
  -F file=@/path/to/book.epub                        # → { "folderName": "..." }

curl -s -X POST http://localhost:5000/api/projects/{folder}/import \
  -H 'content-type: application/json' -d '{ "reread": false }'
```

The file is an `.epub`, `.txt` or `.fountain` of at most 100 MB. It is stored as `source.epub`, `source.txt` or `source.fountain`;
`filename` in the reads is the name it was uploaded under. `/workspace` doesn't serve it.
Title, bookTitle and author are stored trimmed; a blank title, one with no folder name in it, a
missing file, or one of another type or size is 400, and a title whose folder already exists is 409. Both
imports answer 204. `reread: true` clears existing content first (safe way to re-import).

Both imports detect scripts (ADR 0020) unless the book says not to. `detectScripts` in the `/import` body turns that
off or on and is remembered; left out, the book's setting holds, and the manual reread, which has no such field,
always follows it. A failed import doesn't change it. `false` with `reread: true` undoes a wrong guess: the labels are
back in the text and the speakers they gave are gone, but Characters made from them stay in the cast.

A `.fountain` file (`fileType: "Fountain"`) has its own reader and is always read as a script, so
`detectScripts: false` is a 422 and changes nothing. Its speeches are stored as described next, a label with the extension
printed after the name (`NELL (O.S.)`). Action and headings are one narrator item per paragraph, quotes included.
Chapters start at the highest level of `#` sections; a manual reread's rules replace those, and are checked against
section names, scene headings and action. What each element becomes:
[#683](https://github.com/deangaddie/ReadToMe/issues/683).

In a script section a speech is one paragraph: its label leaves the text and is stored as
`scriptLabel` on each spoken item, and quotes don't split it. An opening direction that is only about delivery (`[Languidly.]`) is the first spoken
item's `voiceInstructions`, with `cueProtected`; a sound inside the speech (`[Coughs.]`) stays in its `text`; any
other direction is a narrator item of its own. A label that is a name sets `characterId`,
creating the Character if no name or alias matches, and `speakerProtected`; `Q.`, `A.` and pronouns leave
the item unattributed. The mutation receipt carries `Characters` when it created any. A text file is
searched as a whole and an EPUB chapter by chapter, for a manual reread the chapters its rules made.
The rules are never checked against a speech.

The automatic import of a text file with a script starts a chapter at each act heading (`ACT I`, `FIRST ACT`)
that has at least 5 labelled paragraphs before the next one, or at each numbered scene when no act does. The
heading is the chapter's `title` and not in its text, and what comes before the first one is a chapter with a
null title. Any other text file is one chapter, titled with the source file's name.

Every read of an EPUB (import, reread and manual reread) has three limits: 250 MB total unzipped size,
10,000 files, and 10,000,000 characters of HTML in one chapter file. One over a limit is a 422 whose
`detail` names the limit and its setting, and the existing content stays as it was. Creating the project
doesn't check them. They are the host's `EpubImport` settings (`MaxUnzippedMegabytes`, `MaxEntries`,
`MaxChapterCharacters`), read at startup.

A manual reread re-splits the stored file by hand-chosen rules instead of the automatic
reader (the book page's "Manual reread" dialog on the wire). It also replaces existing content:

```bash
curl -s -X POST http://localhost:5000/api/projects/{folder}/import/manual \
  -H 'content-type: application/json' \
  -d '{ "hasMultipleVolumes": false, "hasMultipleParts": true,
        "part": { "mode": "Prefix", "prefix": "Part" },
        "chapter": { "mode": "Roman" } }'
```

`mode` is `Prefix` (needs a non-blank `prefix`), `Arabic` (bare numbers) or `Roman`. `volume` is
read only when `hasMultipleVolumes`, `part` only when `hasMultipleParts`; `chapter` is always
required. A switched-on level without a valid rule is 400; a reader failure is 422.

The book writes (`/commands`, both imports, pronunciation add/edit/delete, voice audio upload and
transcribe) accept an optional `X-Origin-Id` header (a GUID); the project PATCH, cover and
narrator-only writes ignore it.
It is echoed as `originId` on the mutation receipt the live hub publishes, so a client can
recognise its own commits among everyone else's. Absent or malformed, the receipt is unattributed.

Inspect the result: `GET /api/projects/{folder}/book` (overview; its `revision` is the book
revision the read ran against, stamped before it as `/status` stamps its own;
its `structureRules` are the **Structure rules** described under `InsertNode` in [book-commands.md](book-commands.md)), then walk
`GET /api/projects/{folder}/nodes/{level}/{id}/children` (volume → part → chapter;
chapter children carry the paragraphs with their items). A paragraph's `isPauseParagraph`
means no items, or a single pause item. An item's `itemType` is `Narration` or `Character` for
speech, derived from its speaker (ADR 0006), or a pause kind. `voiceInstructions` is the item's
delivery cue; items arrive in `orderKey` (fractional position key) order. Four read-only fields say
what the line remembers (ADR 0020): `scriptLabel` (the speaker label a script printed, or null),
`speakerProtected` and `cueProtected` (no run changes that value), and `cueAsked` (a run has answered
for the cue, so an empty one means "plain", not "never asked").

`GET /api/projects/{folder}` returns the project metadata, including
`narrator: { characterId, displayName, isLinked }` — who narrates the book.
`isLinked: false` is the normal case: nobody in the cast narrates, `characterId` is
the seed Narrator row and `displayName` is `"Narrator"`. There is no null case. Set
or clear the link with `SetNarratorCharacter` ([book-commands.md](book-commands.md)).

It also carries `detectScripts` (the setting above, `true` by default) and `scriptFound`: what the last import found,
or null for an ordinary book. `scriptFound.chapters` lists only the chapters with a script: `id`, `title` and
`partTitle` (each title may be null), `speeches`, how many of them were left `unattributed`, how many directions became `cues`,
how many the narrator reads (`narratedDirections`), and `labels` with their `count` and `speaker` (null for a label
that is not a name). It is a record of the import: later edits don't change it, so a chapter's `id` may be gone.
A Restore brings both back.

Project-level metadata and the cover image:

```bash
curl -s -X PATCH http://localhost:5000/api/projects/{folder} \
  -H 'content-type: application/json' -d '{ "title": "New title", "author": "A. Author" }'
  # omitted fields stay as they are; values are trimmed; a blank title/bookTitle is 400; the folder name never changes

curl -s -X PUT http://localhost:5000/api/projects/{folder}/narrator-only-mode \
  -H 'content-type: application/json' -d '{ "enabled": true }'     # → 204

curl -s -X PUT http://localhost:5000/api/projects/{folder}/cover \
  -F file=@/path/to/cover.jpg                        # jpg/jpeg/png/webp ≤ 10 MB → { "coverImage": "cover.jpg" }
curl -s -X DELETE http://localhost:5000/api/projects/{folder}/cover   # → 204, also when there was none

curl -s -X DELETE http://localhost:5000/api/projects/{folder}          # → 204; the folder and everything in it, and its Series membership; 422 when the folder will not go
```

The PATCH, narrator-only and cover writes answer 409 while the project is restoring or another
writer holds it, 404 when the Book has no project row, and 422 only for a fault nobody foresaw,
which the host logs.

The cover is served at `/workspace/{folder}/{coverImage}`; `GET /api/projects` lists
`coverImage` and `fileType` (`Epub` | `Text` | `Fountain`) per project alongside the audio counters.
A project that can't be opened or read (a corrupt database, or one whose migration lock stays held)
is still listed: `fileType: null`, its folder name as the title, and zero counters. The host logs why.
`GET /api/projects` and `GET /api/projects/{folder}` also carry `series: { seriesId, name, position } | null`.

## Project status and checkpoints

Where the project stands, in one read:

```bash
curl -s http://localhost:5000/api/projects/{folder}/status
curl -s http://localhost:5000/api/projects/{folder}/nodes/Chapter/{chapterId}/status   # one node's summary
```

Units differ: `items` counts items, while `attribution`, `audio`, `review` and `pauseParagraphs`
(no items, or one pause item) count paragraphs; `nodes` holds the same roll-ups per volume, part
and chapter id. `characters` excludes the seed Narrator row; `charactersWithLines` counts speakers (narration
included, credited to the linked narrator when there is one) and `readyVoices` how many of them
have a voice with audio. `waitingCues` counts lines of the book: `lines` have a speaker other than the
narrator, no delivery cue, and were never asked for one; `scriptLines` are those of them with a Script
label, which `attribution/enqueue` with `unprocessedOnly` takes. They have a speaker, so they are not
in `attribution.remaining` and don't hold up the Speakers review. Both reads reseed the node roll-ups from the database, so they are
current even with no UI open, and hub clients receive the corrected `nodeStatus` deltas.

A Pipeline step the user has checked holds a **checkpoint**. `checkpoints` lists only the steps
that have one, keyed by step id (`Import | Structure | Speakers | Text | Voices | Titles |
Pauses | Audio | Export`), the same name as the route segment; a checkpoint's `state` is
`Confirmed` or `Skipped`. Set, replace or clear one:

```bash
curl -s -X PUT http://localhost:5000/api/projects/{folder}/checkpoints/Structure \
  -H 'Content-Type: application/json' -d '{"state":"Confirmed"}'   # Confirmed | Skipped | Open → 204
```

Structure, Text and Titles take `Confirmed` or `Skipped`, Speakers only `Confirmed` and Pauses
only `Skipped`. The other steps are done by their data, so any state on them is a 422, `Open`
included. `Open` deletes the row. Repeating the state a row already holds changes nothing and
still answers 204. The same state on a stale row reconfirms it. The refreshed `/status` arrives
through the `Checkpoints` receipt. A step that isn't one of the nine ids is a 404. A book with no
content is a 422 "Read the book first", and a body without `state` is a 400. A reread or a clear
deletes every checkpoint.

A Book change that disturbs a checkpoint marks it `stale` in the same commit, keeping its `state`
and `at`, and that command's receipt also carries `Checkpoints`. A split at a Part or Chapter, or a
Volume, Part or Chapter merge, delete or insert, stales Structure, Titles and Pauses. A Volume, Part or Chapter rename
stales Titles. `ApplyBookEdits` stales Text when it rewrote item text and Titles when it rewrote a
title. Nothing else stales a checkpoint, including paragraph and item edits, Add titles and Add
pauses.
