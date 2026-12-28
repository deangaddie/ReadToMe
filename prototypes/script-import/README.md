# Script import: test set and baseline

Throwaway tooling for wayfinder map #670, built for #673. It lives on the branch `prototype/script-test-set`, which is never merged. The prototypes (#674, #675, #676) branch from it, change the import code there, and run the two commands below. No app code is changed on this branch.

## Commands

Run from the repo root. Each takes under 30 seconds.

```bash
pwsh prototypes/script-import/compare.ps1     # normal books: does import still give exactly what it gave before? Exit 1 on any difference
bun prototypes/script-import/score.mjs        # scripts: how many speeches, speakers and directions does import get right? --misses lists them
bun test prototypes/script-import/score.test.mjs
```

Both run the real import (`BookUseCases.ImportAsync`, through `ImportDump/`) into a temporary workspace and read the Book back. A dump lists characters, structure, paragraphs, items, speakers and every other stored value that is not empty, so a new column shows up by itself.

`compare.ps1 -Update` rewrites the baselines. Run it only with unchanged import code. `bun extract.mjs --review` rebuilds the Gutenberg files in `expected/`; it needs the dumps that `score.mjs` leaves in `out/scripts`.

## What is where

| Path | Holds |
|---|---|
| `baseline/` | Today's import of the seven epubs in `tools/browse/books/` |
| `texts/` | Six Gutenberg texts, unaltered, licence included, downloaded 2026-12-28 |
| `written/` | Three examples written for this: a short name-above script, a story with a `Q.`/`A.` section broken up by narration (two witnesses), a Fountain file |
| `expected/` | One JSON line per paragraph of each script section |
| `openings.json` | Every distinct opening direction, sorted by kind |
| `baseline-scripts/` | Today's import of the script texts, so changes outside a script section show |

**Local novels:** `compare.ps1` also checks the books listed in `.scratch/script-import/local-books.txt` in the main checkout, and keeps their dumps beside it. That folder is git-ignored. Never commit anything from it. `local-scripts.txt` there names the two private script samples. One of them is in `local-books.txt` too: its transcript section is the one place where a difference is right.

## The expected files

- `label`: as printed. `speaker`: the Character import should assign, or null with `why` (`not a name`, `group`). Compare without regard to case.
- `opening`: a direction right after the label. `openingKind`: `delivery`, `action`, `both`, `addressee` or `other`.
- `spoken`: the speech with label and opening removed. Directions later in the speech are still in it, and are listed in `later`.
- `is` (Anthony trial and our story): who really speaks a `Q.` or `A.`, for #676.
- `simultaneous`: one of several speakers in one block. `twoSpeakers`: a question and its answer in one paragraph.
- `debatable`: no settled rule covers it. Not scored as a speech.
- `kind: "other"`: not a speech, imports as today.

| Script | Speeches | With a named speaker | Opening directions | Scored on |
|---|---|---|---|---|
| *Earnest* | 879 | 877 | 138 | EPUB, text |
| *Pygmalion* | 1,025 | 1,022 | 364 | EPUB, text |
| *Anthony* trial | 701 | 113 | 6 | text |
| *Savannah* trial | 1,339 | 182 | 3 | text |
| *Moby Dick* ch. 40 | 45 | 42 | 13 | EPUB, text |
| *This Side of Paradise*, Book Two ch. 1 | 368 | 279 | 91 | EPUB, text |
| Written: `lighthouse` | 6 | 6 | 2 | text |
| Written: `the-ferry-inquiry` | 14 | 0 | 1 | text |
| Written: `the-last-loaf` | 9 | 9 | 3 | Fountain |

Today's import scores 0 on every row, as it should.

## How far the expected files were checked

An agent checked them. The owner has not.

- The labels are a list made by hand from every label-shaped line in each text, not a detector's guess.
- Extracted from the text files, then compared with the EPUBs: every speech agrees, in the same order, in *Earnest*, *Moby Dick* and *Paradise*. *Pygmalion* differs only in its two blocks where several people speak at once (17 speeches there, 2 paragraphs in the EPUB).
- Every unlabelled paragraph in those four was read (its opening words) to find a missed label. The two trials have no EPUB check, and there only label-shaped lines were read.
- All 545 distinct opening directions were read and sorted by kind once. The line between `delivery` and `both` is a judgement; #675 may move it.
- `is` follows the "Examined by" lines. It was not checked question by question.

## Limits

- *Anthony*'s and *Savannah*'s EPUBs are not scored: today's reader repeats part of the first and drops nearly all of the second.
- `score.mjs` reads a delivery cue from `VoiceInstructions` and matches it by its letters, so a reworded cue counts as wrong.
- Directions later in a speech are ignored when matching. How they end up is not scored.
- Fountain elements other than speeches name their `element`, but what each should import as is still open on the map.

## Detection prototype (#674, branch `prototype/script-detection`)

The rules are in `src/Read2Me.Services/Books/ScriptDetector.cs`, a pure function run per chapter by `BookContentPersister`. The two readers now keep blank lines (`BlankBefore`) and `<br>` (`Lines`). Openings all go to the narrator here; sorting them is #675. Fountain is not handled: it needs its own reader.

Build once, then run the checks side by side:

```bash
dotnet build prototypes/script-import/ImportDump
bun prototypes/script-import/score.mjs --no-build --misses           # "extra" = a named speech nothing expected
pwsh prototypes/script-import/compare.ps1 -NoBuild -Only Gutenberg   # and -Only Local
dotnet prototypes/script-import/ImportDump/bin/Debug/net11.0/ImportDump.dll --sweep <book>...   # detection only, over several settings
```

Stress texts for `--sweep` (Gutenberg plain text, not committed), `https://www.gutenberg.org/cache/epub/<id>/pg<id>.txt`:
ordinary 10, 46, 84, 98, 135, 345, 972, 996, 1079, 1184, 1322, 1400, 1564, 2591, 2600, 65238; with script 1533, 1642, 2542, 4300, 7986. Their counts were not checked by hand.

## Sorting opening directions (#675, branch `prototype/script-directions`)

The rules are in `src/Read2Me.Services/Books/ScriptDirection.cs`, a pure function: a direction in, a delivery cue or null out. Null means the narrator reads it. `ScriptDetector` calls it for each opening, and the cue goes on the first spoken item.

```bash
dotnet prototypes/script-import/ImportDump/bin/Debug/net11.0/ImportDump.dll --sort prototypes/script-import/openings.json prototypes/script-import/openings-unseen.json
dotnet prototypes/script-import/ImportDump/bin/Debug/net11.0/ImportDump.dll --openings <text file>...   # every opening and what it became
```

`openings-unseen.json` is 300 of the 965 distinct openings in Gutenberg 790, 854, 3790, 4023 and 5722, picked by hash. An agent sorted them by hand before running the rules on them, and the rules were not changed afterwards. The owner has not checked them.

In `score.mjs`, "cue wrong" counts delivery directions left to the narrator too, and a cue is only looked for on speeches it found.

## Who is `Q.` and `A.` (#676, branch `prototype/qa-labels`)

`labels.mjs` asks llama who speaks each `Q.`/`A.` (and `HE:`/`SHE:`) line: `line` (the app's Chapter prompt), `full` (the app's Full batch prompt) or `block` (one call per run of labelled lines). It reads `expected/`, not the import. Needs llama on port 8080, so stop `audiocpp` first.

```bash
bun prototypes/script-import/labels.mjs anthony block                     # also savannah, ferry, paradise
bun prototypes/script-import/labels.mjs anthony line                      # 10 minutes
bun prototypes/script-import/labels.mjs savannah full --model qwen-28b --limit 42
bun prototypes/script-import/labels.mjs anthony block --roster import --open   # only names import knows, and new names allowed
bun prototypes/script-import/labels.mjs anthony block --blind             # nobody is named in the text shown
bun prototypes/script-import/name-check.mjs                               # replays saved block answers, dropping names the text does not contain
```

Run `name-check.mjs` from this folder. *Savannah*'s true speakers are typed by hand per block in `labels.mjs`, read off the lines around each block by an agent; 13 lines the text does not settle are not scored.
