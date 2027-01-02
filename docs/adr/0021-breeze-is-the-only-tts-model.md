# Breeze is the only TTS model

## Status

accepted (2027-01-02). Decided in [#687](https://github.com/deangaddie/ReadToMe/issues/687), from the listening tests in
[#684](https://github.com/deangaddie/ReadToMe/issues/684). Replaces the parts of
[ADR 0010](0010-single-audiocpp-tts-runtime.md) that keep a provider type per model. The single audio.cpp container and
the TTS gate stand.

## Context

The app offered four models for paragraph TTS (Breeze, VoxCPM2, Chatterbox, Qwen3 Base) and three for voice design
(Breeze, VoxCPM2, Qwen3). Script import ([ADR 0020](0020-scripts-are-detected-at-import.md)) turns printed directions
into delivery cues and sounds in brackets, so the model has to perform both:

- **Delivery cues.** Breeze follows them. VoxCPM2 barely does. Chatterbox and Qwen3 ignore them.
- **Sounds in brackets**, such as `(cough)`. Breeze performs them. Chatterbox and Qwen3 read the word aloud, in all 10
  clips tried.

Every other model also cost its own client, settings, request shape and tests, and some needed workarounds of their own,
such as a carrier phrase spoken before short text and trimmed off afterwards.

## Decision

- **Breeze is the only model**, for paragraph TTS and for voice design. VoxCPM2, Chatterbox and Qwen3 TTS are removed,
  with the carrier prefix, the word timestamps it used and the unused per-sentence path.
- **A model that replaces or joins Breeze must support delivery cues and sounds in brackets.**
- **The provider type stays as a thin seam.** Adding a model takes an enum member, a settings record with its schema
  fields, a client and its registration, a `server.json` entry, and its listing in the web app and ContainerHealth.
  There is no plugin system. The web app shows the Type field only when an area has more than one type.
- **Stored configs of a removed type are deleted by a migration.** If one was active, the oldest Breeze config becomes
  active, or none if there is no Breeze config. Removed enum values stay reserved.
- **The model ID belongs to the config.** A per-voice override can't set it, so an override stored for a removed model
  can't send a request to it. Stored overrides are left as they are, and keys Breeze doesn't know are ignored.
- **The Reference Limit keeps its values.** 5 MiB is audio.cpp's cap on audio sent inline. 30 s used to match VoxCPM2's
  limit and is now our own choice.

## Consequences

- **No model is left for commercial use.** Breeze's licence is research and non-commercial, and covers the audio it
  produces.
- A workspace that used only removed models has no active TTS config after the upgrade, until the user adds a Breeze one.
- Audio already generated, and voices designed with a removed model, are kept and still play. Breeze clones those voices
  from their reference audio like any other.
- The removed models' GGUF folders are no longer read. The user can delete them (`Infra/README.md`, "Removing the GGUFs
  of removed models"); nothing deletes them automatically.
