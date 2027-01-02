# PROTOTYPE: the cue form and guidance Breeze performs best (#735)

Throwaway, never merged. Branched from `prototype/voice-direction-set` (#733), with the same voices and lines. No audio is committed: Breeze's licence is non-commercial.

- `cues.mjs`: every cue, written by hand before any clip was heard.
- `run.mjs`: makes the clips through the app, on a copy of #733's workspace in `out/ws`. Start the host from this branch at `:5050`, with `audiocpp`, `whisper` and `mpnet-base-v2` running, then `R2M_WS=$PWD/out/ws bun run.mjs`. It resumes.
- `page.mjs`: a blind listening page. `score.mjs`: unblinds the pasted answers, or counts accuracy-check failures.

| Round | What it compares | Clips |
|---|---|---:|
| `form` | ten emotional lines: nothing (guidance 1) and five ways to write the cue (guidance 3) | 120 |
| `whisper` | two whispered lines, three forms, guidance 2, 3 and 4 | 36 |
| `neutral` | six calm lines: nothing at guidance 1 and 0, a light cue at 2 and 3 | 48 |
| `turn` | six lines that change, one cue against a cue that names the turn | 24 |
| `guidance` | the ten emotional lines, three longer forms, guidance 2, 2.5 and 4 | 180 |

Seeds 1007 and 2007 throughout.

## Ratings

`answers-form.json` (round 1), `answers-guidance.json` (round 2, which also has the plain sentence at guidance 4) and `answers-special.json` (round 3) are the owner's blind ratings. `f`: 0 no, 1 a little, 2 mostly, 3 fully. `q`: 0 natural, 1 odd, 2 spoils the line. `x`: cut off. `p…f`: one person? 0 yes, 1 mostly, 2 no.

`score.mjs <round> <answers>` unblinds them, and `stats.mjs` compares the forms. They read the keys from `out/`; copies are in `keys/`. The conclusions are in #735.
