# Gutenberg scripts and transcripts, and their layouts (#671)

Research for wayfinder map #670, checked 2026-12-28. Every quotation is from Project Gutenberg, apart from short Fountain syntax examples from its own page.

## Short answer

| Use as | Book | Why |
|---|---|---|
| Name above | *The Importance of Being Earnest*, [844](https://www.gutenberg.org/ebooks/844) | 877 speeches in one pattern, square brackets only |
| Label in front | *Pygmalion*, [3825](https://www.gutenberg.org/ebooks/3825) | 1,009 speeches; hard cases: no full stop before a bracket, unbracketed stage directions, two-speaker blocks, prose preface and afterword |
| Q/A transcript in narration | *Trial of Susan B. Anthony*, [18281](https://www.gutenberg.org/ebooks/18281) | 588 `Q.`/`A.` paragraphs plus named labels, among long arguments and speeches |
| Q/A transcript, second sample, **text file only** | *Trial of the Officers and Crew of the Privateer Savannah*, [36306](https://www.gutenberg.org/ebooks/36306) | 1,157 `Q.`/`A.` paragraphs. Its EPUB imports as the Gutenberg licence and nothing else today |
| Ordinary book, short script section | *Moby Dick*, [2701](https://www.gutenberg.org/ebooks/2701), chapter 40 | One chapter of 135; 45 speeches, round brackets. Nearby chapters are good near-misses |
| Ordinary book, long script section | *This Side of Paradise*, [805](https://www.gutenberg.org/ebooks/805), Book Two chapter 1 | One chapter; 368 speeches with `NAME:` labels, round brackets, `HE:`/`SHE:` |

All six carry "Public domain in the USA" in their Gutenberg RDF record (`https://www.gutenberg.org/cache/epub/<id>/pg<id>.rdf`, `dcterms:rights`). That is Gutenberg's US statement, not a worldwide one. The same records give death years for Wilde (1900), Shaw (1950), Melville (1891) and Fitzgerald (1940). I did not check any other country's law.

## What contradicts or strains the map

1. **Rule 8 is wrong for *Pygmalion*.** Unlabelled paragraphs in a whole-file script go to the previous speaker unless all bracketed. Between "ACT I" and the end of the play there are 79 unlabelled paragraphs in the EPUB, and none is all bracketed. About 70 are stage directions in plain prose ("Titterings. Popular interest in the note taker's performance increases."), five are act headings, and only two continue a speech. The rule would voice the directions as Higgins, Liza and so on. *Earnest* has a smaller case: three unbracketed scene descriptions, plus its headings and "ACT DROP".
2. **"Whole-file script" does not mean the whole file is script.** *Pygmalion* has a prose preface and a 24-paragraph prose afterword. Rule 8 would give the afterword to the last speaker. Both plays also end with the Gutenberg licence as a chapter.
3. **Round brackets carry the directions in both ordinary books.** In *Paradise* 91 speeches open with one and 21 have one later. Rule 4 leaves the later ones in the speech, so Rosalind would say "(After a moment she rises and with her eyes closed feels her way to the door...)". Rule 7 does not say whether it covers round brackets; it needs to.
4. **Rule 5 needs an answer for labels that are not names or initials.** `SHE:`/`HE:` (89 speeches in *Paradise*) are Rosalind and Amory, so the rule creates Characters "She" and "He". *Pygmalion*'s Liza is `THE FLOWER GIRL` first and `LIZA` later. The map already accepts that second kind ("no guessing").
5. **Settled layout 1 misses three label shapes:** a name with no punctuation before a bracket (`HIGGINS [chuckling...] Oh`), a dash (`JUDGE HUNT--The Court cannot...`), and a direction before the full stop (`DAGGOO (_grimly_). None.`).
6. **Labels are not reliably upper case in an EPUB.** *Anthony*'s text file has `THE COURT:`; its EPUB has `<span class="smcap">The Court</span>:`, which imports as "The Court:". An upper-case-only test would pass the text file and miss the EPUB.
7. **Rule 8's "a blank line ends the speech" has a Fountain exception:** a line holding two spaces keeps the speech going. `TextFileReader` trims lines, so it cannot see the difference.
8. **Rule 11 joins the two-speaker blocks** in *Pygmalion* into one speech, because the speakers alternate line by line with no blank line.

The charting facts about `TextFileReader`, `<br>` and *Earnest* arriving as label in front are all confirmed.

## Method

I downloaded the plain text (`cache/epub/<id>/pg<id>.txt`) and the EPUB 3 with images (`ebooks/<id>.epub3.images`) once each, counted patterns with a script, and read the passages quoted. For import I ran the files through the real `TextFileReader`, `EpubFileReader` and `ParagraphSplitter` from commit `2935ef72`, using a throwaway console program outside the repo. No app code changed.

Quotations here use straight quote marks where Gutenberg has curly ones. Counts are pattern matches, not a hand-marked truth set. "L" numbers are lines in the Gutenberg text file, which moves when Gutenberg updates a book:

| Book | Gutenberg date | Text file SHA-256 starts |
|---|---|---|
| 844 | updated 2025-11-10 | `1b8a58099bb1` |
| 3825 | updated 2021-04-13 | `bf2518b5c0f1` |
| 18281 | released 2006-04-28 | `c7e538bd490e` |
| 36306 | released 2011-06-03 | `952ecbb8f552` |
| 2701 | updated 2026-10-09 | `b5e88b71a1cd` |
| 805 | updated 2020-06-22 | `1ed81df9b664` |

### What import does to every layout today

- **Text file:** every non-empty line becomes a paragraph, blank lines vanish, and the whole file is one chapter, including Gutenberg's header and licence (`TextFileReader.cs`). All six files are hard-wrapped near 70 columns, so one speech becomes several paragraphs. Italic underscores stay in the text.
- **EPUB:** each block element becomes one paragraph, `<br>` becomes a space, and inline tags vanish, so bold, italics and classes such as `stage` are lost (`ChapterHtml.cs`).
- **Items:** `ParagraphSplitter` splits on quote marks only. A speech with no quotation in it becomes one narration item with its label and directions inside. A quotation within a speech becomes a separate dialogue item.

| Book | Text file paragraphs | EPUB paragraphs |
|---|---|---|
| 844 | 3,228 | 1,000 |
| 3825 | 3,509 | 1,170 |
| 18281 | 6,807 | 1,820 (its text is 1,593; see below) |
| 36306 | 18,022 | **47** (its text is 2,899; see below) |
| 2701 | 19,230 | 2,861 |
| 805 | 9,068 | 2,851 |

### Two EPUB reader problems found on the way

- **36306 loses the whole book.** Its contents list has one entry, the licence, and that entry has an anchor. `TryBuildFromNav` then builds chapters from the contents list alone, so the other 2,852 paragraphs are dropped. Gutenberg's EPUB 2 file gives the same result. `ReadLinesAsync`, which supplies the source lines for manual import, does return all 2,899.
- **18281 repeats text.** It imports 712 `Q.`/`A.` paragraphs from a source with 588. `BuildPart` adds the parent entry's *whole file* as an introduction when its first child is in another file, and here that file also supplies the earlier chapters. Its contents list is also poor: chapters are named "TRIAL OF" and "AN".

Neither is about scripts, and neither is on the map. They matter here because they distort any test that counts paragraphs in these two EPUBs.

## Name above: *The Importance of Being Earnest* (844)

```text
ALGERNON.
[Inspects them, takes two, and sits down on the sofa.] Oh! . . . by the
way, Lane, I see from your book that on Thursday night, when Lord
```

```html
<p>ALGERNON.<br/>
Did you hear what I was playing, Lane?
</p>
```

- **Label:** upper-case name and full stop, alone on its line, speech on the next line with no blank between. Nine speakers: JACK 218, ALGERNON 201, CECILY 152, GWENDOLEN 101, LADY BRACKNELL 84, CHASUBLE 42, MISS PRISM 41, LANE 21, MERRIMAN 17. In the EPUB the label has no tag of its own; only `<br/>` marks it.
- **Group labels:** two, both label in front with no full stop: `GWENDOLEN and CECILY [Speaking together.] Your Christian names are` and `JACK and ALGERNON [Speaking together.] Our Christian names!` (L3210, L3213). The "and" is lower case.
- **Directions:** square brackets only. In the EPUB 138 speeches open with one, and 118 have one later. Of the openings, 98 are three words or fewer. Openings mix delivery (`[Languidly_._]`) with action (`[Sitting down on the sofa.]`). Inside the text file's brackets the final full stop is often in its own underscores; the EPUB has it clean.
- **Unlabelled:** 63 paragraphs across the three acts in the EPUB, headings included, 49 of them all bracketed (`[Enter Lane.]`). Two are a direction followed by speech that belongs to the previous speaker, for example `[Enter Algernon, very gay and debonnair.] He does!` (L1614).
- **Wrapped lines:** 464 of 877 speeches run past one line in the text file.
- **Multi-paragraph speeches:** only those two bracket-led continuations.
- **Headings and cast:** `FIRST ACT` (`<h2>`), `SCENE` (`<h3>`), an unbracketed scene description, then `ACT DROP` or `TABLEAU` at the end. The front has a cast list, one name per line, and a theatre cast list in the form `Merriman: Mr. Frank Dyall.`, a run of "Name: text" lines that is not speech.
- **Imports as:** EPUB, label in front (`ALGERNON. Did you hear what I was playing, Lane?`), three act parts each with one chapter called "SCENE", and the cast list run together as one paragraph. Text, the label is a paragraph by itself and each wrapped line another.

## Label in front: *Pygmalion* (3825)

```text
THE MOTHER [on her daughter's right] Not so long. But he ought to have
got us a cab by this.

THE MOTHER. But we must have a cab. We can't stand here until half-past
```

```html
<p class="dialog">
PICKERING. They found a nest with four eggs in it:
</p>
<p class="stage">
They laugh heartily at their own wit.
</p>
```

- **Label:** `NAME. speech`, or `NAME [direction] speech` with **no full stop after the name**. Names include titles with a full stop (`MRS. PEARCE`), hyphens (`THE PARLOR-MAID`) and articles (`THE NOTE TAKER`). One label is mixed case: `Miss EYNSFORD HILL [going to him...]` (L2055).
- **One person, several labels:** `THE FLOWER GIRL` then `LIZA`; `A BYSTANDER` then `THE BYSTANDER`; `THE SARCASTIC BYSTANDER` and `THE SARCASTIC ONE`.
- **Group labels:** `SEVERAL BYSTANDERS`, `THE BYSTANDERS GENERALLY`. `THE GENTLEMEN` (L355) appears once, for a line that reads as one man's.
- **Simultaneous speech:** two blocks where each line has its own speaker and no blank line separates them, one introduced by "Higgins and Pickering, speaking together:" (L2512), one with braces (L1746). In the EPUB each is one `<p class="noindent">` with `<br/>` between lines, so each imports as a single paragraph with alternating labels inside.
- **Directions:** square brackets, 364 opening and 211 later. An opening direction can be long (up to 56 words) and can be action, not delivery. A later one often sits before the sentence's full stop: `Sorry [he rushes off].` Round brackets are rare and are part of the speech.
- **Stage directions between speeches:** plain prose, no brackets. In the EPUB many carry `class="stage"`, which import drops.
- **Wrapped lines:** 614 speeches in the text file. Verse inside a speech is on indented lines.
- **Multi-paragraph speeches:** two, both starting with a bracket (L1171, L1738).
- **Headings and cast:** `ACT I` to `ACT V` as `<h2>`; no cast list. The preface comes first. The afterword follows a row of asterisks.
- **Imports as:** EPUB, one paragraph per speech, a chapter per act, the afterword inside the "ACT V" chapter.

## Q/A transcript: *Trial of Susan B. Anthony* (18281)

```text
_Examined_ by Mr. Crowley:

Q. Mr. Jones, where do you reside?

A. 8th ward, Rochester.
```

```html
<p><i>Examined</i> by Mr. Crowley:</p>
<p>Q. Mr. Jones, where do you reside?</p>
<p>A. 8th ward, Rochester.</p>
```

**Verified:** plain `Q. ` and `A. `, one paragraph each, blank line between, no markup on the label.

- **Counts:** Q 302, A 286. They are not strictly paired: objections and rulings come between.
- **Who is asking changes without the label changing.** Lines such as `_Cross-Examination_ by Judge Selden:` or `By JUDGE SELDEN:` say who. The witness is introduced in narration: `BEVERLY W. JONES, a witness, called in behalf of the United States,`.
- **Named labels in the same section:** `MR. CROWLEY:`, `JUDGE SELDEN:`, `THE COURT:`, about 59 in the EPUB.
- **Dash labels:** the sentencing exchange (L2923 on) uses `JUDGE HUNT--` and `MISS ANTHONY--`, 16 in the EPUB, where the dash is `—`. A good small named-speaker section.
- **Looks like a label, is not:** `THE COURT addressed the jury as follows:`.
- **Directions:** rare. Round, opening: `Q. (Handing witness two books.) State whether...`; square, later: `[Pointing on the book.]`. `Q. (By the Court).` names the questioner instead. Whole-paragraph square brackets hold editorial notes: `[This witness was not cross-examined.]`.
- **Wrapped lines:** 143. **Multi-paragraph answers:** none found. Counsel's arguments do run over many unlabelled paragraphs, such as Judge Selden's numbered propositions after L2400.
- **Group labels and cast list:** none.

## Q/A transcript: *Savannah* privateers trial (36306)

```text
_Q._ Have you read an account of the capture of this vessel?

_A._ Yes, sir; I read it at the time.
```

```html
<p>
<i>
Q.
</i>
Have you read the account in the newspapers of the capture of the Savannah privateers?
</p>
```

**Verified**, with one difference from the search summary: the label is italic, so the text file has `_Q._`, not `Q.`. `SpeechMarkers`' initial pattern does not match that form. The EPUB gives a clean `Q. `.

- **Counts:** Q 583, A 574, between L1155 and L7732 of about 21,000 lines, so most of the book is counsel's argument in prose.
- **Named labels:** `_Mr. Evarts_:`, `_The Court_:`, mixed case, about 183 in the EPUB.
- **The same names also open narration:** `_Mr. Larocque_ submitted that the juror was not indifferent.` Only the colon tells them apart.
- **Two speakers in one paragraph:** eight paragraphs hold question and answer together, for example `_Q._ In June and July last you were United States Commissioner? _A._` then `From the 15th of June.` (L5196). Rule 6 leaves such a paragraph whole, so it cannot have one right speaker.
- **Questioner lines:** `_By Mr. Larocque_:`.
- **Directions:** rare; `[Producing warrant.]` opens one question, and round brackets carry the reporter's notes: `(Question repeated.)`.
- **Wrapped lines:** 418. **Multi-paragraph answers:** none clear. One reporter's note is followed by more of the answer (L4719).
- **Headings, cast list, group labels:** no heading tags reach the contents list; no cast list or group label seen.

## Ordinary book, short section: *Moby Dick* chapter 40 (2701)

```text
PIP. (_Sulky and sleepy._) Don't know where it is.

DAGGOO (_grimly_). None.

ALL. Aye! aye!
```

```html
<p>
  DUTCH SAILOR. Grand snoozing to-night, maty; fat night for that. I mark
```

- **Where:** "CHAPTER 40. Midnight, Forecastle.", L7066 to L7275. The EPUB chapter is 51 paragraphs including its heading, 45 of them labelled.
- **Label:** `NAME. speech`, direction either after the full stop or before it. Labels can start with a digit (`1ST NANTUCKET SAILOR`), hold a full stop (`ST. JAGO'S SAILOR`), or be a description (`MATE'S VOICE FROM THE QUARTER-DECK`).
- **Few repeats:** no label occurs more than three times, so a "five repeats per label" test finds nothing. Counting all labels together works.
- **Group label:** `ALL`, three times.
- **Directions:** round brackets, italic inside: opening, mid-speech, closing, and as whole paragraphs (`(_Sings, and all follow._)`).
- **Unlabelled:** `HARPOONEERS AND SAILORS.` looks like a label with nothing after it. The two songs are `<pre>` blocks, each imported as one paragraph.
- **Wrapped lines:** yes, blank line between speeches. **Multi-paragraph speeches, cast list:** none.
- **Must not match elsewhere in the book:** chapters 37 to 39 open with a stage direction but are unlabelled monologue. Chapter 108 has one label, `AHAB (_advancing_).`, then unlabelled dialogue. The whale classification has `BOOK I. (_Folio_), CHAPTER I. (_Sperm Whale_).`, which has the same shape as a label with a direction.

## Ordinary book, long section: *This Side of Paradise* (805)

```text
      CECELIA: Pink?

      ROSALIND: (Outside) Yes!
```

```html
<p>
      ROSALIND: (Outside) Yes!
    </p>
```

- **Where:** Book Two, "CHAPTER 1. The Debutante", L6701 to about L8115. The EPUB chapter is 499 paragraphs: 368 labelled, 131 not, 50 of those all bracketed.
- **Label:** upper-case name, colon. ROSALIND 110, AMORY 65, SHE 46, HE 43, CECELIA 31, MRS. CONNAGE 31, ALEC 24, GILLESPIE 12, RYDER 6. No group labels.
- **Directions:** round brackets, 91 opening (`(Quickly)`, `(Outside)`), 21 later. Some bracketed directions run over **several paragraphs**, so the first has no closing bracket and the last no opening one (from `(CECELIA ceases and goes out...`, and Rosalind's long introduction at L6818).
- **Unlabelled prose** opens the chapter and returns between scenes, so script and narration share one chapter.
- **Wrapped lines:** 134 labelled paragraphs across the book. Every line of the text file is indented six spaces, which import trims. **Multi-paragraph speeches:** two, each a speech that breaks into quoted verse, which is its own paragraph with no label. **Cast list:** none.
- **Must not match elsewhere:** the letter openings `MY DEAR BOY:` (L6428, L9102) and `DEAR BAUDELAIRE:` (L6567).

## Near-misses in the seven committed epubs

I searched them for an upper-case label or `Q.`/`A.` at the start of a paragraph, ignoring chapter headings. None has a script section, so they stay pure regression checks. Two will test the detector:

- *Pride and Prejudice* starts chapters with small-caps names that import as `MR. BENNET was among the earliest...` and `MR. COLLINS was not a sensible man...`. A pattern that stops at `MR.` reads that as a label.
- *Alice* has `CHORUS. (In which the cook and the baby joined):`, one label with a direction.

## Fountain rules that matter for import

Source: <https://fountain.io/syntax/>, read 2026-12-28.

| Element | Rule |
|---|---|
| **Character** | A line entirely in upper case, with an empty line before it and none after. Needs at least one letter (`R2D2` yes, `23` no). Leading spaces or tabs are allowed and ignored. |
| **Forced character** | Starts with `@`; the `@` is removed and the case kept (`@McCLANE`). |
| **Extension** | Round brackets after the name on the same line, upper or lower case: `MOM (O. S.)`, `HANS (on the radio)`. |
| **Dual dialogue** | `^` as the last character of the second character line. Spaces before it are ignored. |
| **Dialogue** | Any text following a Character or Parenthetical. Single line breaks are kept. |
| **Parenthetical** | Follows a Character or Dialogue element and is wrapped in `( )`. The examples put it on its own line, and one speech can have several. |
| **Dialogue end** | An empty line. The next text is judged afresh and is Action if nothing else fits. To keep a gap *inside* a speech, the "empty" line must hold two spaces. |
| **Action** | Any paragraph that is nothing else. Every line break counts, and leading spaces are kept. Also the fallback when in doubt. |
| **Forced action** | Starts with `!`. Needed for an upper-case line directly followed by another line, which would otherwise be Character and Dialogue. |
| **Scene heading** | Blank line before and after, starting with `INT`, `EXT`, `EST`, `INT./EXT`, `INT/EXT` or `I/E` followed by a dot or a space, in any case. May end in a scene number between `#` marks. |
| **Forced scene heading** | One leading `.` followed by a letter or digit; the `.` is removed. `...` does not count. |
| **Transition** | Upper case, blank line before and after, ends in `TO:`. Forced with a leading `>`. |
| **Centred text** | `> THE END <`; counts as Action. |
| **Lyrics** | Forced only, with a leading `~`, which is removed. |

Must also not be read aloud: the title page (`Key: value` lines at the very top, with values indented three or more spaces or a tab), notes `[[ ]]`, boneyard `/* */` (may span blank lines), sections (`#`), synopses (`=`) and page breaks (`===`). Emphasis marks `*`, `**`, `_` need stripping; `\` escapes them.

Two consequences for our rules:

- `[[ ]]` is a note, so square brackets do not mean a direction in Fountain. Round brackets do.
- A Fountain title page is a run of `Key: value` lines, the same shape as `NAME: speech`.

The page's own downloads end in `.fountain`; its rules say nothing about how to recognise a file.

## Not verified

- Copyright outside the USA.
- Label counts by hand. A mistyped label would be missed by the patterns.
- Gutenberg's other formats (HTML zip, older EPUB variants), except the EPUB 2 of 36306.
- Fountain's reference parser and test files; only the syntax page was read.
- Whether other ordinary books have shorter or cleaner script sections. I stopped at two that work.
