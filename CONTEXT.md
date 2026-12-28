# Read2Me — Domain Context (index)

Domain vocabulary for ReadToMe. Use these terms exactly in code, tests, and discussion. The glossary is split by area under [context/](context/) — **load only the file(s) for the area you're working in**, not all of them. When a new load-bearing concept is named, add it to the matching file (or add a new file + an index line here).

| Area | File | Covers |
| ---- | ---- | ------ |
| Book structure, view, selection, status | [context/book-structure.md](context/book-structure.md) | Volume…ParagraphItem hierarchy, speech vs pause + `NarrationRule`, Book Hierarchy, Edit plan, Edit session, Edit source, Alias, Book mutation + receipt, Book command, Refusal kind, Character paragraph, paragraph/audio item selection, Roll-up, Generatable item, Node Status Badge/roll-up |
| Project history | [context/history.md](context/history.md) | History, History step, Step scope, Background run, Project state, State file, View a step, Restore, Busy, Restoring, Deleting, Project activity gate |
| Voice rules | [context/voice-rules.md](context/voice-rules.md) | Voice, Voice Rule, default rule, Position, Anchor, evaluation, effective Character, `VoiceResolver`, `NodeOrderTables`, `AnchorSpanResolver`, dangling anchor, rule editor, resolved preview, Reference Limit |
| Book series | [context/series.md](context/series.md) | Series, Series position, Poster, Series character, Linked character (series), Differs from series, Link suggestion, Not the same, Series copy |
| Character attribution | [context/attribution.md](context/attribution.md) | Character attribution, unattributed, processed/unprocessed, Character Queue + what it asks about, Script section, Script label, Protected speaker, Protected cue, Cue asked, Cue-only question, Exchange, item attribution/frozen boundaries/chunk, Chapter prompt style + chapter pass, roster grammar + `Unknown` answer, speech-tag rules (rule tag, rules-discover), delivery cue, escalation chain, narrator link + linked character + `narrator` wire alias |
| LLM infrastructure | [context/llm.md](context/llm.md) | Constrained completion (JSON schema or GBNF grammar), Completion Runner, completion scanner stop, Run outcome, Thinking budget, Health streak, Saved key |
| Audio pipeline | [context/audio-pipeline.md](context/audio-pipeline.md) | Normalisation, Canonical WAV, TTS provider, TTS gate, TTS model loading, Audio Queue, Audio Gen Stream, Audio Retry, pipeline/resolver/recorder seams, outcomes, Sentence Chunking, Pronunciation + Pronunciation list, Spoken text, Stale take |
| Queueing (shared) | [context/queueing.md](context/queueing.md) | Work queue, Worker turn, Queue outcome, Work outcome, Disposition, Plan, apply product, Attempt state — the shared queue vocabulary |
| Semantic verification | [context/semantic-verification.md](context/semantic-verification.md) | Semantic Similarity Check, Semantic Rescue, `ISemanticVerifier` |
| Audiobook assembly & live-event infra | [context/assembly.md](context/assembly.md) | Audiobook Assembly, manifest, pauses, concat/chapters/cover, `EventBroadcaster<T>`, `VoiceBatchRunner`, Sweep Phase |
| Container health dashboard | [context/container-health-dashboard.md](context/container-health-dashboard.md) | Service Adapter, shared operator-console boundary |
| Web front end | [context/web.md](context/web.md) | Web app, Live relay + event family, Project feed + Catch-up, Activity centre, Reader mode, Book address + Book link, Pipeline step, Preflight sheet, Setup check, Managed service status, `r2m-*` component library, Web E2E, Blocked reason, Edit gate |
