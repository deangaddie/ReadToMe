# How Breeze descriptions and instructions should be written

Research for [#734](https://github.com/deangaddie/ReadToMe/issues/734), part of the map [#732](https://github.com/deangaddie/ReadToMe/issues/732). Read on 2027-01-02. Nothing was generated or listened to: everything here comes from documents, data files and source code.

Labels: **Documented** = the maker says it. **Source** = read in code. **Measured** = counted from the benchmark files. **User report** = one person's experience in an issue. **Inferred** = my conclusion, untested.

## Answer

**Delivery cue.** One sentence, about 50 to 160 characters, naming the feeling and how it sounds. Add the situation only when it changes the sound, as an "as if…" clause: "Say it whispering, very quiet and tense, as if you are afraid of being overheard." BreezeBlue says two or three choices are usually enough. For a change inside the line, use two sentences and name the words where it turns.

**Voice description.** One or two sentences, about 140 to 250 characters: age, gender, pitch, accent, one or two textures, usual pace, and an emotional centre. Keep the scene's emotion out of it. Write the sample text as something the character would say.

**Guidance.** The makers disagree with themselves. The model's README says 4 for both jobs; the newer hosted guides say 2 to 4 for design and 1 to 3 for directed lines. Testing 2.5, 3 and 4 is right, and 2 is worth adding.

**Two things in our pinned build matter:**

1. An item with no cue is not sent plain. audio.cpp silently adds the instruction "Speak clearly and naturally."
2. There is one guidance number. It strengthens the instruction only, never the likeness to the reference.

**Not found:** any published score by kind of instruction beyond three broad groups, any test of a reference that disagrees with the instruction, and anything about a clipped *first* word.

## Sources and versions

| Source | Version read |
|---|---|
| Our audio.cpp image | The digest in `Infra/docker-compose.yml` carries the label `org.opencontainers.image.revision=b0b8c225230edd368f2b97882932d93147c7a209` (27 October 2026, shortly after v0.9.3). Read from the [registry](https://ghcr.io/v2/0xshug0/audio.cpp/manifests/sha256:05a2e7de7ac4b4730012beba471c684966f80b17da6d0ba7e8417caa8eceed39). All audio.cpp links below use this commit. |
| Official inference code | [`breezeblue-ai/breeze-tts@a43d19e`](https://github.com/breezeblue-ai/breeze-tts/tree/a43d19e718b322e1cb3b2aa66f6d37d7945f4b21) |
| Direction benchmark | [data `a5e7f96`](https://huggingface.co/datasets/BreezeBlue/TTS-Voice-Direction-Benchmark/tree/a5e7f96b7470aace51533bc02c1bffe5edae2fdb), [code `c6db436`](https://github.com/breezeblue-ai/TTS-Voice-Direction-Benchmark/tree/c6db43648cb8968f99319207becc2090c61ac4d4) |
| Design benchmark | [data `a1c8cf3`](https://huggingface.co/datasets/BreezeBlue/TTS-Voice-Design-Benchmark/tree/a1c8cf3487620b2f71d6d8db3e584639e2fc3680), [code `bbe4621`](https://github.com/breezeblue-ai/TTS-Voice-Design-Benchmark/tree/bbe46215cf0da646d43027a2548c970279451000) |
| Hosted guides | [Voice instruction prompting](https://docs.breezeblue.ai/guides/voice-instruction-prompting.md), [Voice Design prompting](https://docs.breezeblue.ai/guides/voice-design-prompting.md), and the matching blog posts on [direction](https://breezeblue.ai/blog/how-to-write-voice-direction-prompts) and [design](https://breezeblue.ai/blog/how-to-write-voice-design-prompts) |

**Caveat on the hosted guides.** They describe BreezeBlue's paid API, which also runs newer models (the [docs index](https://docs.breezeblue.ai/llms.txt) names Breeze TTS 2.6). They don't say their advice was tested on the open weights we run.

## 1. Wording, length and structure

### Delivery instructions

**Measured** over all 700 directions in [`voice_direction_dataset.jsonl`](https://huggingface.co/datasets/BreezeBlue/TTS-Voice-Direction-Benchmark/blob/a5e7f96b7470aace51533bc02c1bffe5edae2fdb/voice_direction_dataset.jsonl):

| Category | Items | Characters: min / median / 90% are under / max | Median words |
|---|---:|---|---:|
| **All** | **700** | **25 / 96.5 / 163 / 200** | **14** |
| Emotion | 150 | 25 / 90.5 / 117 / 159 | 14 |
| Acoustic attributes | 100 | 31 / 78.5 / 115 / 144 | 12 |
| Role | 100 | 84 / 150 / 182 / 199 | 22 |
| Composition | 100 | 41 / 106 / 140 / 168 | 16 |
| Variation (a change) | 50 | 111 / 158.5 / 182 / 200 | 25 |
| Communicative intent | 50 | 89 / 146.5 / 180 / 199 | 23 |
| Physiological state | 50 | 43 / 77 / 99 / 137 | 11.5 |
| Accent | 50 | 66 / 71 / 80 / 93 | 10 |
| Vocal events | 50 | 40 / 48.5 / 57 / 62 | 9 |

- Only 21 of 700 (3%) fit in the 40 characters our cues are limited to today. None is longer than 200, which is also the app's limit for a cue typed by hand (`SetItemDeliveryCueMutationImplementation.MaxLength`).
- 584 of 700 are one sentence. The longest have three. Almost all Variation items have two.
- They are phrases or sentences, never bare adverbs. The shortest is "A voice heavy with shame." About two thirds open with a command such as "Speak…", "Deliver…" or "Start…"; others describe the voice.
- They describe sound, not plot. A typical emotion item: "Speak with sharp, genuine astonishment, as if reacting to an unbelievable sight."

**Scenes and causes.** 50 of 700 use "as if" or "as though". A few others give a cause or listener directly, such as "A corporate manager dealing with an incompetent colleague, speaking with tense, restrained anger…". None retells a scene at length, so the benchmark says nothing about long context.

**What the maker advises.** Documented in the [guide](https://docs.breezeblue.ai/guides/voice-instruction-prompting.md):

- Five things to choose from: situation, intent, emotion with its limit ("restrained panic"), rhythm and emphasis, and physical state. "Two or three useful decisions are often enough."
- Its five examples for one line are 81 to 116 characters, and all five include an "as if…" clause.
- Avoid contradictions, identity changes and exact timing. Age, accent and core texture belong to the voice, not the instruction.
- Write in the language of the text.
- It gives a prompt for an LLM that writes instructions. The inputs are the text, scene, listener and intended effect; the output is two or three directions.
- The [blog post](https://breezeblue.ai/blog/how-to-write-voice-direction-prompts) says to include only context that "changes how the line should sound".

A BreezeBlue team member also says the model takes ["both short and long phrases"](https://huggingface.co/BreezeBlue/Breeze-TTS-2/discussions/15) and that plain "whispering" is a valid instruction, with guidance 2 to 4.

**A change within a line.** All 50 Variation items describe a *sudden* change; none asks for a gradual one. Most say where it happens: 37 quote words from the line, and most of the rest name a point such as "the final sentence" or "after the pause". The pattern is: "Start with a confident, reassuring tone. At the word 'Wait', suddenly shift to terrified, breathless alarm…". The [Variation rubric](https://github.com/breezeblue-ai/TTS-Voice-Direction-Benchmark/blob/c6db43648cb8968f99319207becc2090c61ac4d4/category_prompts/variation.txt) gives only partial credit for a change in the wrong place. A gradual build is not evidenced in the data, though BreezeBlue's blog [suggests one](https://breezeblue.ai/blog/choose-ai-voice-library-design-or-clone) ("Build from calm confidence to genuine excitement").

**Sounds.** Instructions shape the whole passage; tags in the text place one sound. For English the documented form is exact, such as `(sighs)`, not `(sigh)` or `[sighs]` ([guide](https://breezeblue.ai/blog/pair-voice-direction-with-audio-tags)). The benchmark's own texts use `[sigh]` and `[laugh]`, so the open model is at least tested on other forms.

### Voice descriptions

**Measured** over all 1,000 prompts in [`tts_voice_design_dataset.jsonl`](https://huggingface.co/datasets/BreezeBlue/TTS-Voice-Design-Benchmark/blob/a1c8cf3487620b2f71d6d8db3e584639e2fc3680/tts_voice_design_dataset.jsonl):

| Text | Characters: min / 10% / median / 90% / max | Median words |
|---|---|---:|
| Description | 110 / 137 / 176 / 213 / 247 | 20 |
| Sample text | 121 / 154 / 172 / 187 / 211 | 32 |

- **Style:** dense keyword fragments, not prose. They open with gender or age, then accent, texture, pace and manner. For example: "Masculine, mid-40s, American. Calm, analytical, professional. Measured, observant, low-register, steady. Quiet authority…"
- **Temperament and conflict are common.** One asks for "Cheerful polite unassuming, sharp methodical intellect"; another for a "fragile ego, condescending". The [judge prompt](https://github.com/breezeblue-ai/TTS-Voice-Design-Benchmark/blob/bbe46215cf0da646d43027a2548c970279451000/eval_prompt.txt) tells the judge to keep contrasts "such as gentle but dangerous, young but weary".
- **Sample texts are in character,** not neutral.

**What the maker advises.** Documented in the [design guide](https://docs.breezeblue.ai/guides/voice-design-prompting.md):

- Natural sentences. Its four worked examples are 173 to 196 characters, so the length matches the benchmark but the style does not. No source compares the two styles.
- One or two textures, not a stack of synonyms.
- "Keep temporary scene emotions out of the identity", but give "a natural emotional center".
- The sample should be what the speaker "would naturally say".
- "more detail does not guarantee a better voice". Backstory helps only when [turned into something audible](https://breezeblue.ai/blog/choose-ai-voice-library-design-or-clone).

## 2. Which instructions score well or badly

Published scores for Breeze TTS 2 on the [direction leaderboard](https://breezeblue.ai/benchmarks/tts-voice-direction), from 1 to 5:

| Overall | Foundational (accent, acoustics, sounds) | Situational (emotion, body, intent, role) | Complex (several at once, changes) | Likeness to the reference |
|---:|---:|---:|---:|---:|
| 4.25 | 4.29 | 4.34 | 4.12 | 0.67 |

On the [design leaderboard](https://breezeblue.ai/benchmarks/tts-voice-design): role fit 78.02 of 100, 708 distinct voices from 1,000 prompts, and 98.5% of transcripts passed.

- Acting instructions score best. Combined and changing ones score lowest, but the gap is small and 4 still means "successful".
- The evaluation code calculates nine category scores, but the page shows only these three groups. No per-item scores are published. **So nobody outside BreezeBlue can say whether whispering, anger or changes score worst,** or whether length matters.
- BreezeBlue made the model and the benchmark, an AI model (Gemini) is the judge, and neither page or repo states the guidance or number of takes used. Treat the numbers as a rough guide.

## 3. When the reference and the instruction disagree

**No source tests this directly.** What is known:

- Documented: the reference carries ["timbre, rhythm, emotion, and style"](https://huggingface.co/BreezeBlue/Breeze-TTS-2), not only identity.
- Source: the model gets both, with the reference and its transcript first, then the instruction and text ([`tokenizer_text.cpp`](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/src/models/breeze_tts/tokenizer_text.cpp#L103-L115)). Neither has fixed priority.
- User report, on audio.cpp: a one-minute sample in a single tone "made it impossible to switch tone" at guidance 1. Cutting it to 10 seconds helped, and guidance 4 solved it even with the long sample ([audio.cpp #760](https://github.com/0xShug0/audio.cpp/issues/760)).
- User report: a 9.7 s reference gave less steady pace than a 27.9 s one, and a wrong reference transcript flattened the delivery while the voice still sounded right ([breeze-tts #25](https://github.com/breezeblue-ai/breeze-tts/issues/25)).

**Inferred:** the reference pulls towards its own mood, more when it is long and even in tone, and guidance pushes back. A calm, in-character reference with guidance above 1 on emotional lines is the safer bet for one voice per book. An emotional reference would leak into calm lines most, because those have no cue and run at guidance 1.

## 4. Guidance

### What is recommended

| Source | Voice design | Directed clone |
|---|---|---|
| [Official README](https://github.com/breezeblue-ai/breeze-tts/blob/a43d19e718b322e1cb3b2aa66f6d37d7945f4b21/README.md) and model card | 4 | 4 |
| Hosted guides | [2 to 4](https://docs.breezeblue.ai/guides/voice-design-prompting.md) | [1 to 3; 1 to 2 for continuous narration](https://docs.breezeblue.ai/guides/voice-instruction-prompting.md) |
| Hosted default | random from 1 to 4 per preview | [1](https://docs.breezeblue.ai/guides/text-to-speech.md) |
| audio.cpp | no advice; [default 1](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/docs/models/breeze_tts.md) | same |
| One user's own tests ([#25](https://github.com/breezeblue-ai/breeze-tts/issues/25)) | | 1.4, because separate clips "diverged audibly" at 4 |

The blog post adds: raise it when the result is too neutral, and lower it when it becomes exaggerated. That user's finding matters to us, because every line in a book is a separate clip.

### `cfg-scale` and `guidance_scale` are the same thing

Yes. Source: both calculate `without + scale × (with − without)`, where "with" and "without" mean with and without the instruction. See [`generation_breeze.py`](https://github.com/breezeblue-ai/breeze-tts/blob/a43d19e718b322e1cb3b2aa66f6d37d7945f4b21/models/generation_breeze.py#L853-L856) and [`generator.cpp`](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/src/models/breeze_tts/generator.cpp#L1901-L1912). audio.cpp's author confirms it is [a renaming](https://github.com/0xShug0/audio.cpp/issues/760). At 1 the instruction still applies; it just isn't strengthened.

For a directed clone, **both sides include the reference** ([`build_clone_negative`](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/src/models/breeze_tts/tokenizer_text.cpp#L117-L126)). So higher guidance pushes the instruction only. Inferred: it can't make the clip more like the reference, and may make it less so.

### Separate reference and instruction guidance

**Not available in our build.** The [request options](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/model_specs/breeze_tts.json) have only `guidance_scale`, and audio.cpp's current main branch is the same. The official Python code contains a two-number version ([`templates.py`](https://github.com/breezeblue-ai/breeze-tts/blob/a43d19e718b322e1cb3b2aa66f6d37d7945f4b21/breeze_infer/templates.py)), but its command line and server always switch it off. BreezeBlue's hosted API uses a reference guidance of 1.5 when there is no instruction ([`use_speaker_boost`](https://docs.breezeblue.ai/guides/text-to-speech.md)); we have no equivalent.

### No cue is not "nothing" in our build

Source: when the instruction is empty, audio.cpp inserts ["Speak clearly and naturally."](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/src/models/breeze_tts/tokenizer_text.cpp#L103-L115), for clones too. The official code sends no instruction at all in that case ([`select_template_name`](https://github.com/breezeblue-ai/breeze-tts/blob/a43d19e718b322e1cb3b2aa66f6d37d7945f4b21/breeze_infer/templates.py)). So our lines without a cue are directed to speak clearly and naturally. The "None" column in #688 probably was too, strengthened by guidance 3 (inferred: I did not see the requests it sent).

**Inferred, untested:** `guidance_scale: 0` would give the official plain clone, because the formula then leaves only the side without an instruction. The server accepts 0, but it does twice the work of 1, and our settings page allows only 1 to 5.

## 5. Instruction length limits

- **Our build sets no limit.** Source: `instruct` is a plain string with no maximum in the [options file](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/model_specs/breeze_tts.json), and neither [`session.cpp`](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/src/models/breeze_tts/session.cpp) nor the prompt code checks or cuts it. `text_chunk_size` (600 characters) splits only the spoken text, and the instruction is repeated for each piece.
- **The hosted API's limits** are 1,000 characters for instructions and 500 each for a voice description and its sample text ([guide](https://docs.breezeblue.ai/guides/voice-instruction-prompting.md), [design guide](https://docs.breezeblue.ai/guides/voice-design-prompting.md)).
- **The model's working space** is 2,048 positions ([config](https://huggingface.co/BreezeBlue/Breeze-TTS-2/blob/main/config.json)), shared by the reference, its transcript, the instruction, the text and the audio produced. 1,500 positions are about 120 seconds of audio, by the [maintainer's figure](https://github.com/breezeblue-ai/breeze-tts/issues/25), so a 30 s reference takes about 375. audio.cpp doesn't check this total. A cue of 200 or even 500 characters is a small part of it (inferred).
- **The practical limit is evidence:** nothing above 200 characters for a cue, or 247 for a description, appears in the benchmarks.

## 6. Clipped first word

**Nothing found.** I searched the issues of the official repo, audio.cpp, Breeze-TTS-2.cpp and the ComfyUI nodes, plus the documentation.

- Two nearby reports concern the **end** of a line: the last syllable cut off ([#38](https://github.com/breezeblue-ai/breeze-tts/issues/38)) and extra sound after the last word ([#39](https://github.com/breezeblue-ai/breeze-tts/pull/39)). In #38 it changes with the seed, and **Whisper still writes the full word**, so our accuracy check could miss it.
- Source: our build decodes from the first frame and removes nothing from the start ([`generator.cpp`](https://github.com/0xShug0/audio.cpp/blob/b0b8c225230edd368f2b97882932d93147c7a209/src/models/breeze_tts/generator.cpp#L1968-L1987)). If a first word is clipped, the model probably produced it that way (inferred).
- BreezeBlue's own cloning keeps up to a second of silence before the first word of a reference, and levels it to −18 LUFS ([cloning guide](https://docs.breezeblue.ai/guides/voice-clone.md)). Whether that prevents clipping is not stated.

## What this means for the prototypes

**For #735 (cue form and guidance)**

- Write the full cue as one sentence of up to about 160 characters, or two for a change. A three-sentence scene summary goes beyond anything the maker shows; include one only to test that.
- Compare the same cue with and without its "as if…" clause. That isolates whether the situation helps.
- For a change, name the words where it turns. Test a gradual build separately.
- Add guidance 2. Listen for lines by one character that stop sounding like one person, as well as for harshness.
- "Nothing" currently means "Speak clearly and naturally." If calm lines disappoint, compare guidance 0.
- Check the last syllable as well as the first word.

**For #736 (designed voices)**

- Test a description of 140 to 250 characters with a temperament and one contrast. Keyword fragments against sentences is a cheap extra comparison.
- The maker's advice favours the calm line in the character's own manner over both today's neutral sentence and an emotional one.
- Compare 2, 3 and 4 as planned. BreezeBlue offers up to three previews per design and tells users to audition them, so it does not assume the first is good.
- When testing an emotional sample, play calm lines without a cue: that is where its mood should leak most.

## Could not establish

- Scores for each of the nine categories, or for single items.
- The guidance and number of takes behind the published scores.
- Whether the hosted guides' advice was tested on the open weights.
- How a reference's mood and an opposing instruction trade off, beyond user reports.
- Any cause of, or fix for, a clipped first word.
