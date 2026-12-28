# PROTOTYPE: how the TTS performs script cues and sounds (#684)

Throwaway, never merged. Needs `audiocpp` and `whisper` running and the owner's local `pride-and-prejudice` project (its voices are cloned).

1. `bun run.mjs` makes and transcribes the clips in `out/` (git-ignored: Breeze audio is non-commercial, never publish it). It resumes.
2. `bun page.mjs` writes `out/listen.html`, the blind listening page. Open it, rate, press **Copy results**.
3. `bun score.mjs answers.json` shows which form each answer was for. `bun score.mjs` alone prints what Whisper heard.

**Round 2** (a sound left in brackets inside a speech): `run2.mjs`, `page2.mjs`, `out2/`, then `bun score.mjs answers2.json 2`.

`answers.json` and `answers2.json` are the owner's blind ratings: `m` is 0 to 2 (not heard or not obeyed, partly, clearly), `q` is 0 natural, 1 odd, 2 spoils the line. The conclusions are in #684.
