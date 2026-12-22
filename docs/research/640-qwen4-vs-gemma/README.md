# qwen4-35b against gemma-12b for character attribution

Data for issue #640, gathered overnight on 2026-12-22/23. **No decision is made here** and no default was changed.

## Results at a glance

1,023 dialog items, 14 chapters, five Gutenberg books. "Best" is the prompt style each model scored best on.

| | Correct | Wrong | Unknown | Time for the set |
|---|---|---|---|---|
| **gemma-12b, Chapter style** (its best) | 869 (84.9%) | **27 (2.6%)** | 127 (12.4%) | **530 s** |
| qwen4-35b, Chapter style | 831 (81.2%) | 49 (4.8%) | 143 (14.0%) | 2,342 s |
| qwen4-35b, Full style (its best), 2 runs | 863, 867 (84.4%, 84.8%) | 63, 53 (6.2%, 5.2%) | 97, 103 (9.5%, 10.1%) | 2,783 s, 2,630 s |
| gemma-12b, Full style, 2 runs | 808, 788 (79.0%, 77.0%) | 82, 98 (8.0%, 9.6%) | 133, 137 (13.0%, 13.4%) | 2,702 s, 2,860 s |
| qwen-28b, Full style (seeded default, reference), 1 run | 828 (80.9%) | 114 (11.1%) | 81 (7.9%) | 2,129 s |

| Speed, Chapter style | gemma-12b | qwen4-35b |
|---|---|---|
| Restarted container → first answer, through the app | 18–19 s | 199–209 s |
| Restarted container → 32-item chapter done | 35–36 s | 261–271 s |
| Per item once loaded | 0.52 s | 2.29 s |
| Prompt reading | 1,097 tok/s | 539 tok/s |
| Generation | 53.8 tok/s | 40.0 tok/s |
| Prompt tokens read per item | 380 | 1,092 |
| GPU memory in use (includes the desktop's 0.6 GB) | 7.9 GB | 7.4 GB |
| Container memory | 5.3 GB | 19–21 GB |

## What the numbers say

1. **On the Chapter style, Gemma was more accurate and 4.4 times faster.** It got 38 more items right and 22 fewer wrong.
2. **The gap in wrong answers comes from one scene.** In the *Two Cities* trial (107 items) the Attorney-General is not on the starting cast. Qwen4 mostly named Mr. Stryver instead; Gemma mostly said unknown. That scene is 26 of Qwen4's 49 wrong answers and 2 of Gemma's 27. Without it, wrong answers are level: Gemma 25, Qwen4 23 of 916. Gemma still has more correct (807 against 772), because Qwen4 says unknown more often (121 against 84).
3. **When the right speaker is missing from the cast**, Gemma guessed wrongly on 5 of 99 items and Qwen4 on 33. When the speaker is on the cast, Qwen4 is slightly less often wrong (16 against 22 of 924) but leaves 77 unknown against 33.
4. **With a complete cast** the order holds: Gemma 955 / 32 / 36 and Qwen4 899 / 38 / 86 (correct / wrong / unknown). Completing the cast helped both models more than the choice of model did.
5. **On the Full style Qwen4 is the better model**, in both runs of each. Qwen4 on Full matches Gemma on Chapter for correct answers, with about twice the wrong ones and five times the time.
6. **Why Qwen4 is slower on the Chapter style:** it reads about three times as many prompt tokens per item (llama reuses less of its cached prompt) at half the speed. Generation speed is a small part.

How firm this is: errors cluster by scene, so the intervals below resample whole chapters. Gemma's lead in wrong answers on the Chapter style is **not** clear of zero (−7.0 to +1.3 points), and its lead in correct answers only just is (0.0 to 7.7). Against Qwen4 on Full, Gemma on Chapter has fewer wrong answers (−8.1 to −0.5) and level correct answers.

All tables: [results/tables.md](results/tables.md). Every answer in every run: [results/items.csv](results/items.csv) (item text is in `labels.json`).

## Method

- **Path:** the real app (Release build of `49b1445e`) and its agent API, through a recording proxy to `read2me-llama`. The workspace was separate; `D:\Dev\Read\WS` was only read.
- **Presets:** `gemma-12b` and `qwen4-35b` exactly as in `models.ini`. One chain rung, thinking off, no escalation.
- **Chapter style:** temperature 0, as the app forces. Same shape as the two Chapter configs already in the app.
- **Full style:** batch 4, max tokens 8192. Both Qwens used the seeded `qwen-28b` attribution sampling (0.7 / 0.8 / presence 1.5), and Gemma used its vendor sampling (1.0 / 0.95). It samples randomly, hence two runs.
- **Isolation:** `docker restart read2me-llama` before every run, checked that no model was resident. No other container was started. Jobs ran one at a time.
- **Cast:** the same hand-written main cast for both ([rosters.json](rosters.json)), not a discovery run. Complete-cast runs add [full-cast-extra.json](full-cast-extra.json).
- **Labels:** [labels.txt](labels.txt), written by Claude and committed (`6463e24f`) before any full run. One 32-item Gemma smoke test ran earlier; its log showed one answer, for an item that was not in doubt. They agree with older labels on all 254 items that could be matched, but those were also written by Claude. **No person has checked them.** 11 items are marked unsure; dropping them changes nothing material.
- **Scoring:** a name off the label is wrong, no name is unknown. A quote inside a character's own spoken account also counts when given to the teller, and a phrase quoted in narration when given to the narrator or diarist.
- **Loading:** the start-up runs load through the app's own model gate. Emptying the Docker VM's file cache first made no difference. Windows' own file cache can't be emptied, so a load straight after a PC reboot may be slower.

## Limits

- Five 19th-century novels, one machine. 279 items are in chapters used earlier to choose Gemma and tune the Chapter prompt; on the 744 new items the picture is the same (610 / 18 / 116 against 590 / 45 / 109).
- The Chapter prompt and its size limit were built around Gemma, so that style favours it.
- 144 of the 1,023 Chapter items are decided by the app's speech-tag rules, not the model (143 correct, for both).
- Not measured: thinking on, escalation of unknowns, casts from a discovery run, delivery-cue quality.
- Qwen4's 199–209 s start-up is inside the app's 300 s model-switch limit, with about 90 s to spare. The benchmark raised the limit to 900 s, so a time-out could not have shown up.
- Times include up to about 1 s per chapter of polling.

## Changes to review

Nothing under `src/` or `Infra/` changed. Everything is in this folder:

- `survey.mjs`, `dumpc.mjs`: list and print chapters. `freeze.mjs`: build the starting workspace. `run.mjs`: one run. `queue.sh`, `queue2.sh`: the night's order.
- `labels.mjs`: check and build `labels.json`. `score.mjs`, `analyse.mjs`, `diff.mjs`: scoring and tables.
- `created-aliases.json`: three Characters the app created that mean someone already on the cast ("Art", "Mr. Jarvis Lorry", "Marquis St. Evremonde"). They count as that person. Added after seeing the results; it turned one wrong answer per Chapter run and 36 in the first Gemma Full run into correct ones.

Left on disk, outside the repo: `D:\Dev\Read\bench-640` (build, workspaces, every request and answer in `runs\<run>\capture.jsonl`). Delete it when the questions are done.

## Ask it again

```bash
node score.mjs                                             # rescore every run
node analyse.mjs                                           # all tables
node diff.mjs gemma-12b__chapter qwen4-35b__chapter        # wrong answers side by side
node survey.mjs dump two-cities 12                         # a chapter's text with item positions
node run.mjs --model qwen4-35b --style Full --tag try2     # another run (GPU)
```
