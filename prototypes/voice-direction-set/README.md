# PROTOTYPE: the voice direction listening set and today's baseline (#733)

Throwaway, never merged. The other prototypes on the map (#732) branch from this one. No audio is committed: Breeze's licence is non-commercial, so clips stay in `out/` (git-ignored).

## The set

Eight whole scenes from three Gutenberg books, 213 spoken lines. Each has a note on how it should sound and is marked emotional or neutral; 58 of them are heard and rated. `scenes.mjs` is the source (arguments, speakers, the heard lines), `notes.mjs` the notes for the rest, `set.json` the same with the book's text, for scripts to read. Paragraph and item numbers are the app's own after an import.

| Scene | Book | Kind |
|---|---|---|
| `proposal` | Pride and Prejudice | argument that builds |
| `ball` | Pride and Prejudice | quarrel under polite words |
| `walk` | Pride and Prejudice | tenderness, and a trap: they discuss an old quarrel |
| `forbid` | Heather's Mistress | argument that builds |
| `cradle` | Heather's Mistress | grief |
| `morning` | Heather's Mistress | calm |
| `vigil` | Sherlock Holmes | fear, whispering, a shout |
| `hat` | Sherlock Holmes | calm |

*Heather's Mistress* (Amy Le Feuvre, [Gutenberg 78661](https://www.gutenberg.org/ebooks/78661), in `books/`) is the little-known book: `gemma-12b` and `qwen4-35b` both say they don't know it (`model-memory.json`). The other two epubs are in `tools/browse/books/`. Each book is whole, so a character's description can be worked out from it.

The arguments and the first 57 lines were labelled before any model was run on the scenes. The other notes, and line `proposal-15-1`, came after today's cues were made but before anyone looked at the cues for those lines. The notes judge a result; they are not cues to send to Breeze.

## Today's baseline

`main` at 4f4a9745, default settings: voices and cues by `gemma-12b` (Chapter style), guidance 3 with a cue and 1 without, normalised and trimmed by the app.

- `today-voices.json`: each voice's description and design prompt. Design seed 733.
- `today-cues.json`: the cue of all 213 spoken items in the scenes.
- `today-clips.json`: each marked line at seeds 1007, 2007 and 3007, its cue and the accuracy check's verdict.

Two things differ from a normal run. The cast was entered by hand, because character discovery invented most of Sherlock Holmes's and missed the twins' household. The speakers in the scenes were set by hand, so a wrong speaker can't spoil a comparison.

## Run it again

1. Start the host from this branch on an empty workspace, at `:5050`: `dotnet run -c Release --project src/Read2Me.App --urls http://localhost:5050 -- --Workspace:FolderPath=<ws>`. Create the projects `pride`, `heather` and `sherlock` from the epubs, with the titles and authors in `scenes.mjs`, and import them.
2. `bun check.mjs` checks the labels against the import and writes `set.json`. `bun labels-page.mjs` writes `labels.html`, for checking them by eye.
3. With `llama`: `bun baseline-llm.mjs` (about 14 minutes), then `bun cues.mjs`. `bun knows.mjs <model>...` asks what a model knows of the books.
4. With `audiocpp`, `whisper` and `mpnet-base-v2`: `R2M_WS=<ws> bun baseline-audio.mjs`.

The workspace these clips came from, with both voices and cues in it, is kept in `out/ws` on the machine that made them: start the host on it to skip steps 1 to 4.

10 of the 174 clips failed the accuracy check, mostly on single words ("Sir William’s" heard as "Sir Williams’"). All are kept.

Voice plans are sampled, so a rerun gives other voices. To keep the same ones, use the design prompts in `today-voices.json` with seed 733.

## Compare something with it

Write clips beside a `clips.json` whose rows have `id` (as in `today-clips.json`), `form`, `seed`, `file`, `text` and `speaker`. Then `bun page.mjs "<title>" out/today/clips.json out/<yours>/clips.json` writes `out/listen.html`, which shuffles the clips of a line and hides which is which. `bun score.mjs <answers.json>` unblinds the pasted answers, emotional and neutral lines apart.
