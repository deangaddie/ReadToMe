# Script test set

What `ScriptImportScoreTests` measures script import against (ADR 0020). Built in [#673](https://github.com/deangaddie/ReadToMe/issues/673).

| Path | Holds |
|---|---|
| `texts/` | Six Project Gutenberg texts, unaltered, licence included, downloaded 2026-12-28. Git keeps them byte for byte (`.gitattributes`) |
| `written/` | Examples written for this: a short name-above script, a story with a `Q.`/`A.` section broken up by narration, and two Fountain files, which `FountainImportTests` checks as stored |
| `expected/` | One JSON line per paragraph of each script section |
| `openings.json` | The 545 distinct opening directions of the scripts, each sorted by hand into a kind (`delivery` or another) for `ScriptDirectionTests` |
| `openings-unseen.json` | The same for 300 from five plays the rules were not written on: Gutenberg 790, 854, 3790, 4023 and 5722 |

| Expected file | Text | Scored on |
|---|---|---|
| `earnest` | 844, *The Importance of Being Earnest* | EPUB, text |
| `pygmalion` | 3825, *Pygmalion* | EPUB, text |
| `anthony` | 18281, the trial of Susan B. Anthony | text |
| `savannah` | 36306, the trial of the officers and crew of the *Savannah* | text |
| `moby-dick-40` | 2701, *Moby Dick*, chapter 40 | EPUB, text |
| `paradise-debutante` | 805, *This Side of Paradise*, Book Two, chapter 1 | EPUB, text |
| `lighthouse`, `the-ferry-inquiry` | ours | text |

The EPUBs of the two trials are left out: when this set was made, the reader repeated part of the first (#682, since fixed) and dropped nearly all of the second (#681, since fixed).

## The expected files

- `label`: as printed. `speaker`: the Character import should assign, compared without case, or null with `why: "not a name"`. A `why: "group"` label has the speaker #685 decides.
- `opening`: a direction right after the label. `openingKind`: `delivery`, `action`, `both`, `addressee` or `other`.
  Only a `delivery` one may become a cue.
- `spoken`: the speech without its label and opening direction. Later directions are still in it, and are listed in `later`.
- `is`: who really speaks a `Q.` or `A.`.
- `simultaneous`: one of several speakers in one block. `twoSpeakers`: a question and its answer in one paragraph.
- `kind: "other"`: not a speech. `debatable`: no rule covers it, so it is not scored.

An agent checked the files, not the owner. That holds for the sorted openings too. The four books with a usable EPUB were extracted from the text file and compared with the EPUB. The two trials have no such second check.

## Known misses

- *Pygmalion*, 3: one block with a brace drawn across it.
- *Savannah*, 30: plain names before the first `Q.` section, names used once, and a question and answer in one paragraph.
