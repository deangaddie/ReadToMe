# Scripts are detected at import

## Status

accepted (2026-12-28). Decided on the script import map
([#670](https://github.com/deangaddie/ReadToMe/issues/670)), spec
[#689](https://github.com/deangaddie/ReadToMe/issues/689). Replaces the part of
[ADR 0015](0015-release-narration-takes-speech-marked-paragraphs.md) that says speech markers are not detected at
import. Amends [ADR 0005](0005-frozen-paragraph-item-boundaries.md),
[ADR 0006](0006-narration-is-a-speaker-not-an-item-type.md) and
[ADR 0013](0013-chapter-pass-attribution-opt-in.md).

It is built in steps, one issue each, listed in the spec. The values on each item come first
([#691](https://github.com/deangaddie/ReadToMe/issues/691)); detection
([#696](https://github.com/deangaddie/ReadToMe/issues/696)) turns script import on.

## Context

A play, a trial transcript or a screenplay prints its speakers as labels (`ALGERNON.`, `Q.`), not with quotation marks.
The import split is a quote scan, so every line became narration and the narrator read the labels aloud. The same
happened to a script section inside an ordinary novel. Release narration (ADR 0015) hands such lines to attribution, but
only after the user finds them, and it leaves the labels in the spoken text.

## Decision

**Import recognises a script, or a script section inside a book, by fixed rules.** There is no LLM. When
the rules are unsure, the answer is "not a script", and the text imports exactly as it did before.

- **Detection** looks for labels at the start of printed paragraphs and needs several of them, from at least two
  speakers, taking turns. The rules and limits are in
  [#674](https://github.com/deangaddie/ReadToMe/issues/674). Capital headers that repeat in ordinary prose are left out:
  words that head letters, notices and prayer books, days, months and times, a word list's entries, and a form's fields
  in their fixed order. Two headers that could both be names, such as `LONDON.` and `PARIS.` in turn, still pass for
  speakers.
- **The label leaves the spoken text and is stored.** Without it, attribution could not tell a `Q.` line from an `A.`
  line.
- **A script paragraph is not split on quotes.** Its directions are what split it
  ([#675](https://github.com/deangaddie/ReadToMe/issues/675),
  [#684](https://github.com/deangaddie/ReadToMe/issues/684)).
- **In a text file with a script, act headings start chapters**
  ([#686](https://github.com/deangaddie/ReadToMe/issues/686)): each needs 5 labelled paragraphs before the next one, which
  skips contents lists. Without acts, numbered scenes do. An EPUB keeps its contents list.
- **A direction is sorted by fixed word lists.** One before the speech that is only about delivery, or only a sound,
  becomes a protected cue. One inside the speech that is only a sound stays in the text, where Breeze performs it. The
  narrator reads the rest, and anything unclear, so no printed word is lost.
- **A wrong guess is undone by rereading the book without detection**
  ([#678](https://github.com/deangaddie/ReadToMe/issues/678)). The Project row stores that choice for later rereads, and
  what the last import found. Those counts aren't taken from the items, which change as the book is edited. Both are
  Project state.
- **Fountain is chosen by its file ending, not detected**
  ([#683](https://github.com/deangaddie/ReadToMe/issues/683)). A `.fountain` file has its own reader, which knows each
  element for certain. Its action is not split on quotes, because in a screenplay those are mostly signs and titles.

### Four values on each item

| Value | Meaning |
| --- | --- |
| Script label | the label as printed, or none |
| Speaker protected | the script gave the speaker, so no attribution run may change it |
| Cue protected | a script direction gave the delivery cue, or the user typed it, so no run may change it |
| Cue asked | a run has answered for the delivery cue, "plain" included |

- **They are on the item, not the paragraph**, because a direction can split a paragraph into items with different
  speakers, and paragraphs are split and merged later.
- **A hand edit always wins.** Changing a protected value keeps its protection, so a run cannot undo the correction.
  Clearing the value removes the protection. Nothing switches protection on or off directly.
- **All four are Project state**, so a Restore brings them back. A difference in them alone keeps the item's audio,
  because none of them changes how the item sounds.

### Two separate questions for the LLM

- **A question for the cue alone**, for a line whose speaker is already settled
  ([#677](https://github.com/deangaddie/ReadToMe/issues/677)). The existing attribution prompts stay as they are.
- **One question per exchange** for labels that are not names, such as `Q.` and `A.`
  ([#676](https://github.com/deangaddie/ReadToMe/issues/676)). An exchange is a stretch of such lines with no other
  paragraph between them, and within one each label is one person.

## Considered options

- **Ask the LLM whether a text is a script, or how to sort a direction (rejected).** Import would depend on the GPU
  service. Asking later is too late for directions: by then a direction is a narrator item, and attribution may never
  delete an item (ADR 0005).
- **Store where a value came from: label, direction, run or hand (rejected).** Every reader would have to work out the
  rule from the origin, and a hand correction makes the origin ambiguous. The rule itself is stored instead.
- **Store only the protections and let an empty cue mean "never asked" (rejected).** "Plain" is also stored as an
  empty cue, so every run would ask about the plain lines again.
- **Work out `Q.` and `A.` once per section (rejected).** Questioners and witnesses change inside a section. Even with
  perfect answers it gets 303 of 588 lines right in the *Anthony* trial.
- **Work them out line by line (rejected).** On the same trial `gemma-12b` got 552 of 588 right in 579 s, against
  588 of 588 in 45 s once per exchange.

## Measured

- **Ordinary books:** the seven Gutenberg epubs in `tools/browse/books/` import with no difference. With the #674
  prototype, 16 more Gutenberg text files, among them the Bible, *The Devil's Dictionary* and *Leaves of Grass*, gave no
  script section.
- **Scripts:** the speeches found in text files, all with the right speaker. `ScriptImportScoreTests` checks them, and
  the EPUBs of four of them, which score the same.

| Script | Speeches found |
| --- | --- |
| *The Importance of Being Earnest* | 879 of 879 |
| *Pygmalion* | 1,022 of 1,025 |
| *Anthony* trial | 701 of 701 |
| *Savannah* trial | 1,309 of 1,339 |
| *Moby Dick*, chapter 40 | 45 of 45 |
| *This Side of Paradise* | 368 of 368 |

- **Opening directions about delivery that become a cue**, against directions sorted by hand
  (`ScriptDirectionTests`). The rules were written on the test set and not changed for the five unseen plays.

| Directions | About delivery | Others, wrongly |
| --- | --- | --- |
| Test set | 216 of 265 | 0 of 280 |
| Five unseen plays | 106 of 131 | 2 of 169 |

## Consequences

- **Ordinary books must import unchanged.** Any difference outside a real script section is a failure, and a test over
  the seven epubs checks it ([#690](https://github.com/deangaddie/ReadToMe/issues/690)).
- **Some scripts are missed**, such as one with a label in its own EPUB paragraph. They import as before, and Release
  narration still works on them.
- **A cue typed by hand is protected in every book**, not only in scripts. Cues typed before this change cannot be told
  from a run's, so they stay unprotected.
- **Existing projects start with the defaults:** no label, nothing protected, nothing asked. So does a History step
  from before this change when it is opened.
- **A correct answer can now be a write.** The first answer that agrees with everything stored still turns Cue asked
  on.
