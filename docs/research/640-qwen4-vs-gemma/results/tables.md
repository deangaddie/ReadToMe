## Accuracy per run

| Run | Items | Correct | Wrong | Unknown | Failed | Wrong share of the names it gave |
|---|---|---|---|---|---|---|
| gemma-12b__chapter r01 | 1023 | 869 (84.9%) | 27 (2.6%) | 127 (12.4%) | 0 | 3.0% |
| gemma-12b__chapter r02 | 1023 | 869 (84.9%) | 27 (2.6%) | 127 (12.4%) | 0 | 3.0% |
| gemma-12b__chapter__fullcast r01 | 1023 | 955 (93.4%) | 32 (3.1%) | 36 (3.5%) | 0 | 3.2% |
| gemma-12b__full r01 | 1023 | 808 (79.0%) | 82 (8.0%) | 133 (13.0%) | 0 | 9.2% |
| gemma-12b__full r02 | 1023 | 788 (77.0%) | 98 (9.6%) | 137 (13.4%) | 0 | 11.1% |
| qwen-28b__full r01 | 1023 | 828 (80.9%) | 114 (11.1%) | 81 (7.9%) | 0 | 12.1% |
| qwen4-35b__chapter r01 | 1023 | 831 (81.2%) | 49 (4.8%) | 143 (14.0%) | 0 | 5.6% |
| qwen4-35b__chapter r02 | 1023 | 831 (81.2%) | 49 (4.8%) | 143 (14.0%) | 0 | 5.6% |
| qwen4-35b__chapter__fullcast r01 | 1023 | 899 (87.9%) | 38 (3.7%) | 86 (8.4%) | 0 | 4.1% |
| qwen4-35b__full r01 | 1023 | 863 (84.4%) | 63 (6.2%) | 97 (9.5%) | 0 | 6.8% |
| qwen4-35b__full r02 | 1023 | 867 (84.8%) | 53 (5.2%) | 103 (10.1%) | 0 | 5.8% |

## Cuts (correct / wrong / unknown)

| Run | on starting cast (924) | missing from it (99) | new chapters (744) | prior chapters (279) | labeller sure (1012) | without Two Cities trial (916) |
|---|---|---|---|---|---|---|
| gemma-12b__chapter r01 | 869 / 22 / 33 | 0 / 5 / 94 | 610 / 18 / 116 | 259 / 9 / 11 | 866 / 23 / 123 | 807 / 25 / 84 |
| gemma-12b__chapter r02 | 869 / 22 / 33 | 0 / 5 / 94 | 610 / 18 / 116 | 259 / 9 / 11 | 866 / 23 / 123 | 807 / 25 / 84 |
| gemma-12b__chapter__fullcast r01 | 874 / 19 / 31 | 81 / 13 / 5 | 688 / 24 / 32 | 267 / 8 / 4 | 950 / 29 / 33 | 861 / 23 / 32 |
| gemma-12b__full r01 | 808 / 73 / 43 | 0 / 9 / 90 | 565 / 63 / 116 | 243 / 19 / 17 | 804 / 78 / 130 | 747 / 71 / 98 |
| gemma-12b__full r02 | 788 / 84 / 52 | 0 / 14 / 85 | 555 / 75 / 114 | 233 / 23 / 23 | 786 / 95 / 131 | 725 / 89 / 102 |
| qwen-28b__full r01 | 825 / 67 / 32 | 3 / 47 / 49 | 581 / 101 / 62 | 247 / 13 / 19 | 822 / 110 / 80 | 765 / 79 / 72 |
| qwen4-35b__chapter r01 | 831 / 16 / 77 | 0 / 33 / 66 | 590 / 45 / 109 | 241 / 4 / 34 | 830 / 47 / 135 | 772 / 23 / 121 |
| qwen4-35b__chapter r02 | 831 / 16 / 77 | 0 / 33 / 66 | 590 / 45 / 109 | 241 / 4 / 34 | 830 / 47 / 135 | 772 / 23 / 121 |
| qwen4-35b__chapter__fullcast r01 | 840 / 11 / 73 | 59 / 27 / 13 | 655 / 33 / 56 | 244 / 5 / 30 | 896 / 38 / 78 | 802 / 34 / 80 |
| qwen4-35b__full r01 | 863 / 33 / 28 | 0 / 30 / 69 | 609 / 52 / 83 | 254 / 11 / 14 | 859 / 59 / 94 | 804 / 38 / 74 |
| qwen4-35b__full r02 | 867 / 25 / 32 | 0 / 28 / 71 | 607 / 48 / 89 | 260 / 5 / 14 | 863 / 50 / 99 | 805 / 39 / 72 |

## By book (correct / wrong / unknown)

| Run | pride-and-prejudice (149) | sherlock-holmes (262) | dracula (172) | frankenstein (114) | two-cities (326) |
|---|---|---|---|---|---|
| gemma-12b__chapter r01 | 145 / 4 / 0 | 245 / 6 / 11 | 157 / 5 / 10 | 109 / 1 / 4 | 213 / 11 / 102 |
| gemma-12b__chapter r02 | 145 / 4 / 0 | 245 / 6 / 11 | 157 / 5 / 10 | 109 / 1 / 4 | 213 / 11 / 102 |
| gemma-12b__chapter__fullcast r01 | 144 / 5 / 0 | 254 / 4 / 4 | 161 / 5 / 6 | 110 / 1 / 3 | 286 / 17 / 23 |
| gemma-12b__full r01 | 134 / 10 / 5 | 236 / 14 / 12 | 149 / 15 / 8 | 104 / 3 / 7 | 185 / 40 / 101 |
| gemma-12b__full r02 | 136 / 10 / 3 | 222 / 13 / 27 | 133 / 33 / 6 | 101 / 4 / 9 | 196 / 38 / 92 |
| qwen-28b__full r01 | 132 / 16 / 1 | 231 / 9 / 22 | 155 / 5 / 12 | 94 / 17 / 3 | 216 / 67 / 43 |
| qwen4-35b__chapter r01 | 140 / 3 / 6 | 240 / 4 / 18 | 128 / 2 / 42 | 106 / 1 / 7 | 217 / 39 / 70 |
| qwen4-35b__chapter r02 | 140 / 3 / 6 | 240 / 4 / 18 | 128 / 2 / 42 | 106 / 1 / 7 | 217 / 39 / 70 |
| qwen4-35b__chapter__fullcast r01 | 131 / 6 / 12 | 251 / 1 / 10 | 136 / 1 / 35 | 111 / 0 / 3 | 270 / 30 / 26 |
| qwen4-35b__full r01 | 138 / 11 / 0 | 245 / 6 / 11 | 158 / 6 / 8 | 107 / 3 / 4 | 215 / 37 / 74 |
| qwen4-35b__full r02 | 140 / 9 / 0 | 248 / 2 / 12 | 157 / 6 / 9 | 106 / 2 / 6 | 216 / 34 / 76 |

## Chapter style: who decided (correct / wrong / unknown)

| Run | speech-tag rule | model |
|---|---|---|
| gemma-12b__chapter r01 | 143 / 1 / 0 | 726 / 26 / 127 |
| gemma-12b__chapter r02 | 143 / 1 / 0 | 726 / 26 / 127 |
| gemma-12b__chapter__fullcast r01 | 143 / 1 / 0 | 812 / 31 / 36 |
| qwen4-35b__chapter r01 | 143 / 1 / 0 | 688 / 48 / 143 |
| qwen4-35b__chapter r02 | 143 / 1 / 0 | 688 / 48 / 143 |
| qwen4-35b__chapter__fullcast r01 | 143 / 1 / 0 | 756 / 37 / 86 |

## By chapter, first run (correct / wrong / unknown)

| Chapter | Items | gemma-12b__chapter | qwen4-35b__chapter | gemma-12b__full | qwen4-35b__full |
|---|---|---|---|---|---|
| pride-and-prejudice 1 | 32 | 31 / 1 / 0 | 31 / 1 / 0 | 32 / 0 / 0 | 32 / 0 / 0 |
| pride-and-prejudice 6 | 50 | 50 / 0 / 0 | 50 / 0 / 0 | 46 / 3 / 1 | 47 / 3 / 0 |
| pride-and-prejudice 8 | 67 | 64 / 3 / 0 | 59 / 2 / 6 | 56 / 7 / 4 | 59 / 8 / 0 |
| sherlock-holmes 3 | 98 | 83 / 6 / 9 | 81 / 3 / 14 | 77 / 10 / 11 | 81 / 6 / 11 |
| sherlock-holmes 6 | 164 | 162 / 0 / 2 | 159 / 1 / 4 | 159 / 4 / 1 | 164 / 0 / 0 |
| dracula 12 | 99 | 95 / 2 / 2 | 79 / 0 / 20 | 88 / 6 / 5 | 94 / 2 / 3 |
| dracula 27 | 73 | 62 / 3 / 8 | 49 / 2 / 22 | 61 / 9 / 3 | 64 / 4 / 5 |
| frankenstein 13 | 44 | 43 / 0 / 1 | 39 / 1 / 4 | 44 / 0 / 0 | 42 / 0 / 2 |
| frankenstein 14 | 32 | 30 / 0 / 2 | 30 / 0 / 2 | 25 / 3 / 4 | 30 / 0 / 2 |
| frankenstein 21 | 38 | 36 / 1 / 1 | 37 / 0 / 1 | 35 / 0 / 3 | 35 / 3 / 0 |
| two-cities 4 | 56 | 8 / 5 / 43 | 13 / 10 / 33 | 4 / 5 / 47 | 12 / 7 / 37 |
| two-cities 7 | 56 | 42 / 1 / 13 | 46 / 2 / 8 | 35 / 7 / 14 | 42 / 3 / 11 |
| two-cities 12 | 107 | 62 / 2 / 43 | 59 / 26 / 22 | 61 / 11 / 35 | 59 / 25 / 23 |
| two-cities 18 | 107 | 101 / 3 / 3 | 99 / 1 / 7 | 85 / 17 / 5 | 102 / 2 / 3 |

## Speed per run

| Run | Model load s | Attribution s | s / item | Items / min | Requests | Median request s | p95 request s | Prompt tok/s | Generated tok/s | Prompt tok read / item | Generated tok / item |
|---|---|---|---|---|---|---|---|---|---|---|---|
| gemma-12b__chapter r01 | 26 | 530 | 0.52 | 116 | 1023 | 0.46 | 0.81 | 1097 | 53.8 | 380 | 7 |
| gemma-12b__chapter r02 | 37 | 536 | 0.52 | 114 | 1023 | 0.46 | 0.81 | 1078 | 53.8 | 380 | 7 |
| gemma-12b__chapter__fullcast r01 | 26 | 555 | 0.54 | 111 | 1023 | 0.48 | 0.81 | 1097 | 53.5 | 401 | 7 |
| gemma-12b__full r01 | 27 | 2702 | 2.64 | 23 | 267 | 9.10 | 20.03 | 1820 | 47.5 | 936 | 100 |
| gemma-12b__full r02 | 26 | 2860 | 2.80 | 21 | 274 | 9.22 | 20.06 | 1844 | 47.2 | 954 | 107 |
| qwen-28b__full r01 | 55 | 2129 | 2.08 | 29 | 219 | 9.31 | 13.42 | 1683 | 49.1 | 485 | 87 |
| qwen4-35b__chapter r01 | 188 | 2342 | 2.29 | 26 | 1023 | 2.18 | 3.17 | 539 | 40.0 | 1092 | 9 |
| qwen4-35b__chapter r02 | 191 | 2370 | 2.32 | 26 | 1023 | 2.20 | 3.21 | 533 | 39.7 | 1092 | 9 |
| qwen4-35b__chapter__fullcast r01 | 193 | 2330 | 2.28 | 26 | 1023 | 2.15 | 3.15 | 545 | 39.7 | 1095 | 9 |
| qwen4-35b__full r01 | 186 | 2783 | 2.72 | 22 | 255 | 11.03 | 15.59 | 567 | 36.9 | 752 | 50 |
| qwen4-35b__full r02 | 195 | 2630 | 2.57 | 23 | 227 | 11.78 | 15.43 | 579 | 37.0 | 720 | 48 |

## Start-up through the app: container just restarted, then attribute P&P chapter I (32 items)

| Run | VM file cache emptied | Queue → first result s | Queue → chapter done s | GPU MiB before → loaded | Container memory |
|---|---|---|---|---|---|
| gemma-12b__chapter__coldstart r01 | yes | 19 | 36 | 613 → 7928 | 5.276GiB |
| gemma-12b__chapter__coldstart r02 | yes | 18 | 35 | 613 → 7928 | 5.274GiB |
| gemma-12b__chapter__coldstart-cached r01 | no | 19 | 36 | 613 → 7928 | 5.279GiB |
| qwen4-35b__chapter__coldstart r01 | yes | 199 | 261 | 613 → 7412 | 20.53GiB |
| qwen4-35b__chapter__coldstart r02 | yes | 209 | 271 | 613 → 7412 | 18.76GiB |
| qwen4-35b__chapter__coldstart-cached r01 | no | 207 | 268 | 613 → 7412 | 20.33GiB |

## Paired differences in percentage points, 95% interval (first runs, resampling chapters)

| A − B | Correct | Wrong | Unknown |
|---|---|---|---|
| gemma-12b__chapter − qwen4-35b__chapter | 3.7 (0.0 to 7.7) | -2.2 (-7.0 to 1.3) | -1.6 (-8.0 to 5.0) |
| gemma-12b__chapter__fullcast − qwen4-35b__chapter__fullcast | 5.5 (0.6 to 11.6) | -0.6 (-7.0 to 2.8) | -4.9 (-9.3 to -1.1) |
| gemma-12b__full − qwen4-35b__full | -5.4 (-8.9 to -2.4) | 1.9 (-2.4 to 6.0) | 3.5 (1.0 to 6.6) |
| gemma-12b__chapter − qwen4-35b__full | 0.6 (-1.1 to 2.4) | -3.5 (-8.1 to -0.5) | 2.9 (0.1 to 6.8) |

## Repeatability

- gemma-12b__chapter: 0 of 1023 answers differ between runs
- gemma-12b__full: 122 of 1023 answers differ between runs
- qwen4-35b__chapter: 0 of 1023 answers differ between runs
- qwen4-35b__full: 77 of 1023 answers differ between runs

## Characters created

- gemma-12b__chapter r01: Art (dracula)
- gemma-12b__chapter r02: Art (dracula)
- gemma-12b__chapter__fullcast r01: Art (dracula)
- gemma-12b__full r01: Mr. Jarvis Lorry (two-cities), Marquis St. Evremonde (two-cities)
- gemma-12b__full r02: none
- qwen-28b__full r01: Godfrey Norton (sherlock-holmes), Judge (two-cities)
- qwen4-35b__chapter r01: Art (dracula)
- qwen4-35b__chapter r02: Art (dracula)
- qwen4-35b__chapter__fullcast r01: Art (dracula)
- qwen4-35b__full r01: none
- qwen4-35b__full r02: none
