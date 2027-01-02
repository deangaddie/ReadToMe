# PROTOTYPE: what a designed voice is made from (#736)

Throwaway, never merged. Branched from `prototype/cue-form` (#735). No audio is committed: Breeze's licence is non-commercial.

- `voices.mjs`: every description, sample text and new cue, written by hand before any clip was heard.
- `run.mjs <round>`: designs the voices and makes the clips through the app, on a copy of #735's workspace in `out/ws`. Start the host from this branch at `:5050`, with `audiocpp`, `whisper` and `mpnet-base-v2` running, then `R2M_WS=$PWD/out/ws bun run.mjs made` or `seeds`. It resumes.
- `page.mjs`, `page2.mjs`: the blind pages. `score.mjs`, `score2.mjs`: unblind the answers.

| Round | What it compares | Voices |
|---|---|---:|
| `made` | description (plain, rich) x sample (neutral, calm, emotional) x two design seeds, and today's voice | 52, of which the owner rated the 28 in Part 1 |
| `seeds` | the winner at design guidance 2, 3 and 4, four seeds each | 48 |

Lines use seed 1007, cues at guidance 4, and no cue at guidance 1.

`answers-made.json`: `v<voice><clip>f` fits 0 to 3, `x` odd, `v<voice>s` suits 0 to 3, `p` one person (0 yes, 1 mostly, 2 no). `answers-seeds.json`: `s<set>v<voice>` keep it (0 yes, 1 if I had to, 2 no), `b` best of three (3 no difference). Keys are in `keys/`; the score scripts read round 1's from `out/`. The conclusions are in #736.
