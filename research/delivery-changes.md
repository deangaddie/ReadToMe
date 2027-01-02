# How often one speech needs more than one delivery

Research for [#744](https://github.com/deangaddie/ReadToMe/issues/744), part of the map [#732](https://github.com/deangaddie/ReadToMe/issues/732). Done 2027-01-02 on `4f4a9745`. Nothing was generated or listened to.

**These are the judgements of one AI reader (Claude), made from text alone.** No person has checked them.

## Answer

**Rarely: about 1 spoken stretch in 100 clearly changes** (range 0.5% to 2%). Counting every doubtful case too, about 3 in 100 (1.8% to 4.5%). In a novel with 5,000 spoken lines that is about 55 clear cases, or about 155 with the doubtful ones.

**Don't build anything for it on this map.** Let the LLM write one cue that names the words where the delivery turns, if #735 hears Breeze follow such a cue. That needs no new data and no joining of audio. Leave cues for parts of an item for later.

Three reasons:

- It is rare, and narration already splits off many of the changes.
- The parts are often tiny. Five of the 21 parts have under 6 words: "but, oh dear!", "Oh, God!", "Good dog, then!". These are the riskiest to make as separate audio.
- Only 5 of the 11 changes fall where our sentence splitter would cut. Three fall inside a sentence. Three fall at a sentence end it misses, because the book prints a dash with no space.

## The numbers

A *stretch* is one quoted piece, already split wherever narration interrupts: one item in the app. The seven books are in `tools/browse/books/`.

### How many sentences

| Sentences | Stretches | Share |
|---|---:|---:|
| One | 5,756 | 62% |
| Two | 1,336 | 15% |
| Three or four | 1,194 | 13% |
| Five or more | 926 | 10% |
| **All** | **9,212** | |

19% are over 200 characters, and 7% over 500, where the app starts to make audio in chunks.

### How many change

From 239 stretches with two or more sentences, weighted back to the real proportions. Shares are of multi-sentence speech. Ranges are 95% and cover only the luck of the sample, not errors of judgement.

| Judgement | Read | Share | Range |
|---|---:|---:|---|
| One delivery throughout | 179 | 79% | 74% to 84% |
| Mild shift one cue covers | 44 | 17% | 13% to 22% |
| **Clear change of feeling** | 6 | 1.7% | 0.3% to 3.4% |
| **Clear change of listener that would sound different** | 4 | 1.3% | 0.1% to 2.6% |
| **Either clear change** | **10** | **3.0%** | **1.2% to 5.1%** |
| Several people talking in one quote | 2 | 0.2% | 0% to 0.5% |
| Not speech (a letter, a note) | 4 | 2.4% of all, left out above | 0.5% to 4.8% |

- **Strictest count:** without 4 doubtful clear ones, 1.6% (0.4% to 3.3%).
- **Widest count:** with 14 doubtful mild ones, 8.1% (4.7% to 11.8%).
- **By length:** 1.4% at two sentences, 3.8% at three or four, 4.2% at five or more. These ranges overlap, so the rise is likely but not shown.
- **One-sentence stretches:** I also read 60. None of the 57 that were speech changed clearly, and the figures below count them as zero. Up to 5% could still do so unseen, which would add up to 3 points to the share of all speech.

### By book

| Book | Multi-sentence stretches | Read | Clear | Share of all its speech |
|---|---:|---:|---:|---|
| *The Sign of the Four* | 394 of 900 | 32 | 3 | 4.5% (0% to 9%) |
| *Dracula* | 691 of 1,519 | 39 | 2 | 2.5% (0% to 6%) |
| *A Study in Scarlet* | 279 of 886 | 30 | 2 | 2.2% (0% to 6%) |
| *Alice's Adventures in Wonderland* | 160 of 1,112 | 28 | 3 | 0.7% (0% to 1.5%) |
| *Pride and Prejudice* | 766 of 1,888 | 41 | 0 | under 2.9% |
| *The Adventures of Sherlock Holmes* | 1,131 of 2,759 | 50 | 0 | under 2.5% |
| *The Call of the Wild* | 35 of 148 | 19 | 0 | under 3.6% |
| **All** | **3,456 of 9,212** | **239** | **10** | **1.1% (0.5% to 2.0%)** |

The samples per book are too small to rank the books.

## The ten clear changes, and two doubtful ones

`‖` marks the change. Numbers match `delivery-changes-labels.tsv`.

| No. | Book | Excerpt | What changes | Words | Where |
|---|---|---|---|---|---|
| 1 | *Sign of the Four* | "Good-morning, Mrs. Smith.— ‖ There is a boatman here with a wherry, Watson." | Smooth farewell, then privately to Watson (doubtful) | 13 + 17 | Sentence end, missed |
| 239 | *Sign of the Four* | "Good dog, then! ‖ Athelney Jones has gone." | To the dog, then news to Watson | 3 + 49 | Sentence end |
| 171 | *Sign of the Four* | "These flashes come upon me at times.— ‖ Just step outside, sergeant … Your friend can remain.— ‖ What do you think of this, Holmes?" | Boast, order, confidence (doubtful) | 44 + 12 + 34 | Two sentence ends, both missed |
| 204 | *Alice* | "But the insolence of his Normans—’ ‖ How are you getting on now, my dear?" | Dry recital, then to Alice | 28 + 8 | Inside |
| 33 | *Alice* | "I’ll stay down here till I’m somebody else’— ‖ but, oh dear!" | Defiance, then "a sudden burst of tears" | 102 + 3 | Inside |
| 235 | *Alice* | "when I grow up, I’ll write one— ‖ but I’m grown up now" | Excited, then "in a sorrowful tone" (doubtful) | 91 + 5 | Inside |
| 25 | *Study in Scarlet* | "She’s Lucy Ferrier from this day on. ‖ Who are you, though?" | Defiance, then curiosity | 20 + 4 | Sentence end |
| 81 | *Study in Scarlet* | "Now put the key on the inside. Thank you! ‖ This is a queer old book I picked up at a stall yesterday" | Brisk orders, then pretended small talk | 26 + 43 | Sentence end |
| 90 | *Dracula* | "I am only too happy to have been of any service! ‖ Oh, God!" | Weak and gentle, then a cry | 11 + 2 | Sentence end |
| 135 | *Dracula* | "…humble to the last hour of his life. ‖ Besides, I know you loved my poor Lucy—" | Steady, then "tears in his voice" (doubtful) | 64 + 8 | Sentence end |
| 189 | *Call of the Wild* | "Mebbe all mad dog, sacredam! ‖ Wot you t’ink, eh, Perrault?" | Softly to the dogs, then to Perrault | Counted as mild | |
| 132 | *Study in Scarlet* | "‘On your head be it, Alice!’ … ‖ ‘I will tell you all, sir.’" | A mother's two tones, retold by a policeman | Counted as mild | |

- **Length of the parts:** median 17 words; 3 of 21 under 4 words, 5 under 6.
- **All ten are at most 500 characters,** so each goes to Breeze as one request today.
- **The narration often says how the change sounds, but afterwards:** "cried Alice, with a sudden burst of tears" (33), "glancing with curiosity" (25), "he cried suddenly" (90), "she added in a sorrowful tone" (235), "I could hear the tears in his voice" (135). Whatever writes the cue must see the text after the line.

**Several people in one quote** (115 and 227, both *Alice*) is a different problem: "Who’s to go down the chimney?—Nay, I shan’t! You do it!" One item has one speaker, so no cue fixes it.

## What each way of handling it would touch

### One cue that names the words where it turns

- **The cue question and its limits.** An attribution run's cue is at most 40 characters. Breeze's own examples of a change run from 111 to 200 characters and mostly quote words from the line ([#734 findings](https://github.com/deangaddie/ReadToMe/blob/research/breeze-instructions/research/breeze-instructions.md)). #732 already expects longer cues.
- **Nothing else for most lines.** The cue stays one string on the item (`VoiceInstructions`) and goes to Breeze unchanged.
- **One trap, for items over 500 characters.** `SentenceChunkedTtsClient` sends the same cue with every chunk, so a chunk without the named words still gets told about the turn. None of the ten was that long.
- **A smaller trap.** Pronunciations and text steps can change the text sent, so quoted words may no longer match.

Whether Breeze follows such a cue is #735's question. This research can't answer it.

### Cues for parts of an item, with the audio joined

Reusing today's chunking is less simple than it looks:

- **Data:** the item has one cue field. Parts need their own cues and a way to mark where each starts that survives a text edit. This reaches the API, Book page, History, Protected cue and the **Stale take** check.
- **`SentenceChunkedTtsClient`** takes one cue for the whole text. It would need one per part.
- **The steps before it:** `TextPreprocessingTtsClient` changes the text before chunks are cut, so marked positions would move.
- **The cutter** ends a sentence only at `.`, `!` or `?` followed by a space: right for 5 of 11 changes. `SentenceChunker` then packs short sentences together and merges a short last chunk into the one before, which would undo exactly these cuts.
- **`WavStitcher`** puts the same silence at every join (300 ms by default). That is wrong in the middle of a sentence. It joins plainly, with no cross-fade.
- **Sound:** each part is a separate request with its own random seed unless one is pinned. Whether the voice matches across a join is untested.
- **What already works:** loudness and the accuracy check run on the joined audio.

It wouldn't break [ADR 0005](../docs/adr/0005-frozen-paragraph-item-boundaries.md), because the item stays whole.

### Splitting the item

ADR 0005 forbids a model to add, split or reword an item, and 1% of lines is no reason to reopen that. A **user** can already do it: shorten the item, insert another after it, and give each its own cue. That is enough for the odd line that matters.

## What it means for #680

[#680](https://github.com/deangaddie/ReadToMe/issues/680) is about directions printed inside a script speech. **It should stay separate. No part of it needs a mechanism from this map.**

- **Voice directions** (`(under her breath)`) are the same kind of problem: one speech, a new delivery from a known point. But the script prints the point, so import can split there by fixed rule. ADR 0005's 2026-12-28 amendment allows that. Where brackets count as directions, import already ends the item, gives the direction to the narrator and starts a new item (`BookContentPersister.SpeechItems`). What's missing is making that direction the next item's cue, as `TakeCue` does for an opening one.
- **Its own example shows the same risk:** "(under her breath) unfortunately." leaves one word to speak alone. If #735 finds that a cue naming a word works, #680 could keep the speech whole and use that. That is a choice for #680.
- **Pauses, actions, asides and untested sounds** have nothing to do with delivery cues.

## Method

1. **Stretches.** `delivery-changes.mjs` ports the rules of `ParagraphSplitter`, `SentenceSplitter` and `ChapterHtml`. I ran the app's real classes over the same files: every multi-sentence count matches, in all seven books. The app finds 12 or 13 more one-sentence stretches per book, 83 in all. They are in Gutenberg's header and licence, which I leave out.
2. **Sample.** Seed 744. At least 8 from each book and length band where the book has that many, the rest in proportion.
3. **Reading.** Each with the two paragraphs before, its own paragraph and the start of the next. Long neighbours were shortened. I wrote the definitions first and read every one without sorting by keyword.
4. **Second look.** 40 again, in another order.

**Definitions** (codes in the labels file):

- **O**, one delivery throughout: a story, an explanation, one mood.
- **M**, mild shift one cue covers: an opening exclamation, a rise within one mood, turning to someone else in the same tone, retelling what others said.
- **F**, clear change of feeling: a director would give two instructions, and one for the whole would be wrong for part of it.
- **W**, clear change of who is addressed that would also sound different. **FW** is both (none found).
- **V**, several people in one quote. Added while reading, for the two *Alice* cases.
- **N**, not speech: a letter, a note, a quoted word.
- Unsure between M and F or W: M, with `?` in the doubtful column. A `?` on F or W means it could be M.

### Where the rough count in #744 differs

It found 9,126 stretches and 41% with two or more sentences; the app's rules give 9,212 and 38%. Comparing sentence counts on the app's own stretches, 903 differ:

- **Titles:** 741. It ends a sentence after "Mr." or "Dr."; the app doesn't.
- **A sentence ending in a closing quote or bracket:** 141. It counts an end there; the app needs the space right after the stop.
- **Other:** 21.

Both counts include quotes that aren't speech: about 2% of multi-sentence stretches, and 3 of the 60 one-sentence ones.

## Limits

- **Agreement with myself: 36 of 40 on the category, 37 of 40 on clear or not.** The second figure flatters me, since most lines are plainly unchanged (kappa 0.38, weak). All three that moved went from mild to clear (77, 132, 189), so 1.1% may be low. Read it with the 3.1%.
- **The second look wasn't blind.** I didn't look at the first labels, but it was the same session and I could remember the text.
- **Ten cases is few.** The shares by book, by length and by kind are rough, and so are the lengths and positions of the parts.
- **The books are old:** published between 1813 and 1903, with long speeches and heavy narration. Modern fiction with less narration may differ.
- **Text only.** Some changes judged clear may sound fine under one cue, and some mild ones may not.

## Run it again

Unpack each epub into its own folder, named after the book, under one parent folder. Then, with Bun:

```bash
bun research/delivery-changes.mjs count   <folder>
bun research/delivery-changes.mjs sample  <folder>
bun research/delivery-changes.mjs recheck <folder>
bun research/delivery-changes.mjs report  <folder> research/delivery-changes-labels.tsv
```
