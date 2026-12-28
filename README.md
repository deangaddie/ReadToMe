# ReadToMe

Converts text, epub and Fountain files into audiobooks via AI-powered character attribution and TTS synthesis.

## Requirements

- **.NET 11 SDK** — <https://dotnet.microsoft.com/download/dotnet/11.0>
- **Docker** (with NVIDIA GPU support) — for AI inference services
- **ffmpeg** — for audio normalisation and m4b assembly (on `PATH`, or its path set on Settings → Audio processing)
- **RTX 3070 or similar** — 8 GB VRAM minimum for GPU containers
- **32 GB RAM**, with the Docker WSL2 VM set to `memory=16GB` in `.wslconfig` — llama keeps the offloaded model layers locked in the VM (see [Infra/README.md](Infra/README.md#host--wsl-memory))

## Build and run

```bash
dotnet build src/Read2Me.App
dotnet run --project src/Read2Me.App
# https://localhost:5001 / http://localhost:5000
```

`Workspace.FolderPath` sets the root data directory. All project folders, databases, audio files, and logs are written here. It must be set: the committed settings files ship it empty, and the host fails at startup on an empty path.

Copy `src/Read2Me.App/appsettings.Local.example.json` to `appsettings.Local.json` in the same folder (git-ignored) and edit its Workspace folder and ffmpeg path.

`EpubImport` limits what an EPUB may hold, because a small file can unzip to far more memory than its own size. An import over a limit is refused, and says which one. The defaults are in `appsettings.json`; override them in `appsettings.Local.json`, with an environment variable (`EpubImport__MaxEntries`) or on the command line, then restart. The host refuses to start if one is zero or negative.

| Setting | Default | Limit |
|---|---|---|
| `EpubImport:MaxUnzippedMegabytes` | 250 | Total unzipped size of every file in the EPUB, in MB of 1024 × 1024 bytes |
| `EpubImport:MaxEntries` | 10,000 | Number of files in the EPUB |
| `EpubImport:MaxChapterCharacters` | 10,000,000 | Characters of HTML in one chapter file; parsing it can take about 60 times its size in memory |

### Web app

The host serves the web app (custom elements on Bun, ADR 0014) at `/app` once it has been built; `/` redirects there. It is a thin
client over the agent API and the live hub, so a change made in one tab, or by an agent, shows in every other.

```bash
pwsh scripts/build-web.ps1                 # bun install + bun run build → src/Read2Me.App/wwwroot/app (git-ignored)
dotnet run --project src/Read2Me.App       # web app at http://localhost:5000/app/
```

For web development with live reload run the host as above and, in a second terminal, `bun run dev` in
`src/Read2Me.Web` (Bun 1.4.2, pinned by `packageManager`; no Node): the dev server on <http://localhost:4300/app/> proxies the API and hub to
`:5000`. Until a bundle exists, `/app` answers with a page that says how to build one. Structure, conventions
and how to add a page: [docs/agents/web/](docs/agents/web/README.md); the web project's own
[README](src/Read2Me.Web/README.md) lists every script.

### Open the app from another device

On plain HTTP to the machine's address (a phone at `http://100.x.y.z:5000` over the tailnet), pages
load but every action is refused with "Refused: a request from another origin". Outside a secure
context the browser sends no Fetch Metadata, and the host refuses an `Origin` that isn't one of its
own ([request isolation](docs/agents/api/README.md#request-isolation-and-security-headers)). For a
demo, start the host with that one origin added for the run, using
`RequestIsolation:AdditionalOrigins`. It is empty by default and takes exact origins (scheme, host,
port) separated by `;`, with no wildcards or ranges. The host logs a warning at start while it is
set, and refuses to start if a settings file sets it. Give it on the command line, so it ends when
the host stops.

```powershell
pwsh scripts/build-web.ps1                     # /app serves the built bundle, so build it first
$ip = tailscale ip -4                          # once the machine is on the tailnet
dotnet run --project src/Read2Me.App -- --RequestIsolation:AdditionalOrigins=http://${ip}:5000
tailscale serve --tcp=5000 tcp://127.0.0.1:5000   # second window, foreground; Ctrl+C ends it
# on the other device: http://<that address>:5000/app/
```

Afterwards, Ctrl+C the serve, then stop the host. The next plain `dotnet run` trusts only its own
origins again.

- Run the host in Development, as `dotnet run` does. Outside Development the host redirects plain
  HTTP to its HTTPS port.
- Serve the host, not the Bun dev server, which is for live reload while you work on the web app.
- The host has no login, so anyone who can reach the served port can use the app. Serve it only on
  your tailnet (never `tailscale funnel`), and only for the demo.

A Tailscale HTTPS name (`tailscale serve --https`, which needs MagicDNS) needs no extra origin,
because the browser then sends `Sec-Fetch-Site: same-origin`.

## Infrastructure services

GPU-backed AI services live in `Infra/`. Run from that directory:

```bash
docker compose up -d llama              # LLM (character extraction / script classification)
docker compose up -d audiocpp          # TTS + voice design — every TTS model (audio.cpp)
docker compose up -d whisper           # CPU Whisper.CPP transcription (accuracy scoring)
docker compose up -d minilm-l6         # Semantic similarity (MiniLM-L6)
docker compose up -d mpnet-base-v2     # Semantic similarity (MPNet-Base-v2)
docker compose stop <service>
docker compose up -d --build           # After Dockerfile/entrypoint changes
docker logs -f <container>
```

Only one GPU-resident container at a time (8 GB VRAM limit). Whisper.CPP and the semantic similarity containers are CPU-only and can run alongside any GPU container.

See [Infra/README.md](Infra/README.md) for full service details, ports, and API reference.

## How it works

1. Import epub/text/Fountain → parsed into Volume/Part/Chapter/Paragraph/ParagraphItem hierarchy
2. LLM (`read2me-llama`) attributes each dialog item to a Character
3. TTS service synthesises audio per ParagraphItem using the Character's voice + the item's optional delivery cue (followed by Breeze)
4. Whisper transcribes generated audio; WER + semantic similarity verify accuracy
5. Verified items assembled into `.m4b` with chapter markers, cover art, and metadata

## First-time setup (in the app)

After `dotnet run`, open <https://localhost:5001>. Configure the AI services under **Settings** (bottom of the left rail) **before** processing a book. Each service page stores one or more named **configs** in `app.db`, with one marked **active**. Start the matching Docker container first, from the **AI services** page or with `docker compose` (see [Infrastructure services](#infrastructure-services)).

| Settings page | Configure | Needs container |
| ------------- | --------- | --------------- |
| **Setup check** | Read-only check of the workspace, ffmpeg and each AI service's container, with what to fix | — |
| **LLM** | LLM server URL + model preset for character attribution, and the attribution chain | `read2me-llama` |
| **Prompts** | Prompt templates for extraction / attribution | — |
| **Paragraph TTS** | TTS service(s) used to synthesise paragraph audio (Breeze / VoxCPM2 / Chatterbox / Qwen3 Base) | `read2me-audiocpp` |
| **Voice design** | Service for generating voices from a text description (Breeze / VoxCPM2 / Qwen3) | `read2me-audiocpp` |
| **Transcription** | Whisper endpoint for accuracy scoring | `read2me-whisper` |
| **Similarity** | Embedding endpoint + pass threshold for Semantic Rescue | `read2me-minilm-l6` / `read2me-mpnet-base-v2` |
| **Audio processing** | WER threshold, retry attempts, pause durations, sentence chunking, post-processing (consonant softening, silence trim), **ffmpeg path** | — |
| **AI services** | Live status of each service's container, with start / restart / stop | — |
| **Themes** | Colour themes | — |

> [!WARNING]
> **External LLMs work, but they aren't really supported, and their API keys are stored unencrypted.**
>
> ReadToMe is built and tested against the local `read2me-llama` container. An LLM config can point at any OpenAI-compatible server and carry an API key, but nothing tunes or tests the app for one, the book's text goes to that provider, and you pay for what it uses.
>
> **The key is stored as plain text in `app.db`**, in the Workspace folder. Anything that can read that file, or a backup or copy of it, can use your key. The app never shows a saved key again or returns it from its API, but that doesn't protect the file.
>
> - Use a key made for this app, with a spending limit.
> - **If you stop using the app, delete `app.db`** (with `app.db-wal` and `app.db-shm` beside it) and revoke the key at the provider. This also deletes every other app setting; your books are in their own folders.
> - **Remove key** in the settings page isn't enough on its own: SQLite can leave the old text in the file. Revoke the key as well.

Audio processing is one settings record, not a list of configs. Leave its **ffmpeg path** blank to use `Ffmpeg:Path` from `appsettings.Local.json`, or `ffmpeg` from `PATH` when that is unset; a path saved here wins over both (press **Test** to probe it).

## Using the app

1. **Create a project** — on **Projects**, click **New project**, enter the book title, project title and author, and pick an `.epub`, `.txt` or `.fountain`. On the project's **Overview**, the Import step's **Read book** parses it into the Volume → Part → Chapter → Paragraph → ParagraphItem hierarchy, shown on the **Book** tab.
2. **Attribute characters** — on the **Book** tab, switch to **Speakers** mode. Select Character paragraphs and click **Attribute…** in the selection bar, or run the whole book from the **Overview**'s Speakers row. **Speakers and delivery cues** works out who speaks; **Delivery cues only** leaves the speakers alone. The Character Queue drains in the background, asking the LLM who speaks each line. Review/correct assignments on the **Cast** tab; add aliases there so alternate names resolve to one Character, and use **Discover** to build the roster up front.

   Every speaker is set from the same picker, on the item chip or the paragraph chip. The narrator is pinned at the top of that list, so a line the splitter misread as narration can be given to a character — and a narrative aside it mistook for dialog can be handed back to the narrator. Assigning to the narrator also stops the queue re-asking that item; clearing a speaker puts it back in the queue as unattributed dialog. Use **Bulk assign speaker** in the selection bar to apply one pick across a whole selection; narration is never swept up by it.
3. **Give each Character a voice** — on the **Cast** tab, add a voice per Character: upload a reference clip (up to 30 s; under 15 s clones best), or design one from a text description (the active Voice design provider). Optionally add **Voice rules** to switch voice over a position range. **Generate voice prompts** and **Generate audio** in the Cast toolbar work on every Character at once. If a character in the book narrates it, link them to the narrator there — narration then reads in that character's voice while staying a distinct speaker from their dialog.
4. **Generate audio** — back on the **Book** tab, switch to **Audio** mode. Select items (or **Select needs audio**) and click **Generate audio** in the selection bar. Each item is synthesised, loudness-normalised, transcribed by Whisper, and verified (WER, with Semantic Rescue as fallback). The activity centre streams per-item progress; failures surface as review items on the node badges.
5. **Assemble the audiobook** — on the **Export** tab, click **Assemble**. The app concatenates all clips (with per-kind pauses), adds chapter markers and cover art, and writes `{projectFolder}/output/{BookTitle}.m4b`. While some items still lack audio the button reads **Assemble…** and, after a confirm, builds a partial `{BookTitle}_partial_{yyyyMMdd}.m4b` instead.

Also in the app:

- **Pronunciations** — the project's Pronunciation list: respell a word so the TTS says it right, and try it out.
- **History** — every change to the book is a History step; view an earlier step read-only or Restore it. Neither can start while the project is busy (attribution, audio, a voice batch or assembly queued or running).
- **Series** — on **Projects**, the Books / Series toggle groups books into a named, ordered series with a poster. Link a Character across books on the series cast board so they share Voices; an edit to a shared Voice is copied to each linked book ([ADR 0018](docs/adr/0018-replicated-series-voices.md), glossary in [context/series.md](context/series.md)).

## Driving it without the UI

The whole production cycle is also an HTTP API, served from the running app on `http://localhost:5000/api/...` — localhost only, no auth. Create a project, import, attribute, generate voices and audio, and assemble, all without opening a browser.

- **Workflow guide**: [docs/agents/api/](docs/agents/api/README.md) — the endpoints by area, one file each.
- **Schemas**: `GET /openapi/v1.json` is the source of truth for request/response shapes; the web app is typed from a checked-in copy ([ADR 0017](docs/adr/0017-openapi-document-is-the-http-contract.md); regenerate with `pwsh scripts/api-types.ps1`).

The four long operations (attribution, audio, voice batch, assembly) return `202 Accepted` and run in the background; poll their status endpoint until the queue is idle, then read per-item outcomes. Errors are RFC 7807 ProblemDetails.

## AI services and when to use them

| Service              | Container                  | Use for                                                                                                                             |
| -------------------- | -------------------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| **llama.cpp**        | `read2me-llama`            | Character extraction and dialog attribution. Run this during the script-processing stage.                                           |
| **audio.cpp**        | `read2me-audiocpp`         | Every TTS model, one loaded at a time: voice cloning for paragraph audio (Breeze TTS 2 — follows delivery cues — VoxCPM2, Chatterbox, Qwen3 Base) and voice design from a text description (Breeze, VoxCPM2, Qwen3 VoiceDesign). Breeze is research/non-commercial: personal use only. |
| **Whisper.CPP**      | `read2me-whisper`          | CPU-only transcription of generated audio for accuracy scoring (WER) and word-level alignment. Run alongside the active TTS container. |
| **MiniLM-L6**        | `read2me-minilm-l6`        | Semantic similarity check — rescues clips that fail WER but are semantically correct. CPU-only.                                     |
| **MPNet-Base-v2**    | `read2me-mpnet-base-v2`    | Same as MiniLM-L6 but a larger model with a different score scale. CPU-only.                                                        |

Typical session: start `llama` for attribution, then stop it and start `audiocpp` + `whisper` for audio generation.

## Databases

The app uses two SQLite databases, both managed automatically with EF Core migrations — no manual setup needed.

If the app is killed in the middle of a migration, its lock is cleared once it is a minute old; until then the affected project shows as "Can't be read", and a restart waits for `app.db`'s lock.

### `app.db` — application settings

Stored in the workspace root (`{Workspace.FolderPath}/app.db`). Shared across all projects. Holds:

- LLM server configs and prompt settings, **including any LLM API key, unencrypted** (see the warning under [First-time setup](#first-time-setup-in-the-app))
- TTS service configs (Breeze, VoxCPM2, Chatterbox, Qwen3 Base)
- Voice design service configs
- Transcription service configs (Whisper)
- Semantic similarity service configs
- Audio processing settings (WER threshold, retry attempts, pause durations, sentence chunking, post-processing steps, ffmpeg path)
- The attribution chain and the active config per service
- Text preprocessing steps (substitutions, sentence-case rules)
- App theme / UI settings

### `project.db` — per-project book data

One database per project, stored at `{Workspace.FolderPath}/{project-folder}/project.db`. Auto-created and migrated on first open. Holds:

- The book hierarchy: Volume → Part → Chapter → Paragraph → ParagraphItem
- Characters, aliases, voices, and voice rules
- Audio review outcomes (WER, Whisper transcript, normalisation result)
- The Pronunciation list and the project's History

Audio files (WAV per ParagraphItem, reference voice WAVs) are stored in the same project folder alongside the database.

Book series are in neither database: each series has its own `series.db` and poster under `{Workspace.FolderPath}/.series/{id}/`, which is never listed as a project.

## Digging deeper

- [CONTEXT.md](CONTEXT.md) — the domain glossary: what a Character paragraph, a Generatable item or an unattributed item actually means, split by area under `context/`.
- [docs/adr/](docs/adr/) — the decisions behind the model, including why item boundaries are frozen after import ([ADR 0005](docs/adr/0005-frozen-paragraph-item-boundaries.md)) and why narration is a speaker rather than an item type ([ADR 0006](docs/adr/0006-narration-is-a-speaker-not-an-item-type.md)).
- [Infra/README.md](Infra/README.md) — service details, ports, and container API reference.

## Known issues

- More betterer error/warning. eg: Audio gen failed because no voice
