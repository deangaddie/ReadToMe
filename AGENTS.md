# AGENTS.md

**ReadToMe** orchestrates AI-powered audiobook production from text scripts: an ASP.NET Core 11 API host, a web front end at `/app` (custom elements on Bun, ADR 0014), and containerised AI services in `Infra/`.

## Sample books

Tests, specs, docs, research and tools use only public-domain books from Project Gutenberg, quoted or bundled. This covers what the repo uses, not what a user imports into the app.

## Commands

Solution: `src/Read2Me.slnx` (slnx format, not sln).

```bash
# Build
dotnet build src/Read2Me.App

# Run (Kestrel)
dotnet run --project src/Read2Me.App
# Per-machine settings (Workspace folder, ffmpeg path): copy src/Read2Me.App/appsettings.Local.example.json to appsettings.Local.json (git-ignored); command line and env vars override it
# https://localhost:5001 / http://localhost:5000 — `/` redirects to the web app at /app (the only UI, ADR 0014)

# Infrastructure services (run from Infra/)
docker compose up -d llama              # LLM service
docker compose up -d audiocpp          # TTS + voice design — Breeze (audio.cpp, ADR 0010)
docker compose up -d whisper           # CPU Whisper.CPP transcription
docker compose up -d minilm-l6         # Semantic similarity
docker compose up -d mpnet-base-v2     # Semantic similarity
docker compose stop <service>
docker compose up -d --build            # After Dockerfile/entrypoint changes
docker logs -f read2me-llama

# Web front end (Bun, src/Read2Me.Web — custom elements, ADR 0014; see its README.md and docs/agents/web/README.md)
pwsh scripts/build-web.ps1              # bun install --frozen-lockfile + bun run build from anywhere; -Check runs bun run check; -SkipInstall for local loops
cd src/Read2Me.Web
bun install --frozen-lockfile           # Bun 1.4.2 pinned by packageManager; no Node needed
bun run dev                             # HMR dev server on http://localhost:4300/app/, proxies /api,/hubs,/workspace,/openapi,/audio-preview,/preview-source to :5000
bun run build                           # emits to src/Read2Me.App/wwwroot/app/ (git-ignored); host serves it at /app
bun run check                           # format:check + lint + typecheck + icons:check + help:check + bun test + build
bun test src/app/core/router.spec.ts    # one spec file
bun run api:types                       # regenerate src/app/api/schema.d.ts from the checked-in src/app/api/openapi.json
bun run icons                           # rebuild the subset icon font from the IconName union (network); icons:check gates offline
bun run help                            # render docs/guide/<step>.md into src/app/help/help.generated.ts (committed); help:check gates in check

# dotnet test runs on Microsoft Testing Platform (global.json; SDK floor: docs/agents/dotnet-sdk.md): filter with xunit's --filter-class/--filter-namespace/--filter-method, not VSTest --filter
# Ordinary books must import unchanged: OrdinaryBookImportTests (its comment: local books, and when a baseline may be rewritten)
# E2E tests: src/Read2Me.E2eTests — xUnit + Playwright over an in-proc host with fake AI.
dotnet test src/Read2Me.E2eTests         # browser tests (Tests/Web) skip unless wwwroot/app holds a built bundle
R2M_E2E_BROWSER=firefox dotnet test src/Read2Me.E2eTests   # whole suite in Firefox (default chromium); the gate runs only Tests.Web there
dotnet test src/Read2Me.E2eTests --filter-namespace 'Read2Me.E2eTests.Tests.Web*'   # only the browser suite (Tests/Web)
# Ad-hoc browser driving of a running host: tools/browse/README.md (or the `verify` skill)

# API contract (ADR 0017): host OpenAPI document → src/Read2Me.Web/src/app/api/openapi.json → schema.d.ts, via the in-proc E2E host (no Workspace touched); commit both files
pwsh scripts/api-types.ps1              # after changing a DTO or endpoint; -NoBuild, -SkipInstall

# PR gate: every CI stage in order, stopping at the first failure (dotnet build, API contract, web check and build, unit, E2E Chromium, E2E Firefox browser tests only)
pwsh scripts/check.ps1                  # -SkipInstall once node_modules are current; installs Playwright Firefox on first use; the E2E stages run the built test app directly, not `dotnet test` (#725), and one hung past -E2eTimeoutMinutes (3) is killed and dumped; first warns (never blocks) when a dependency file differs from main or dotnet-dump is missing
pwsh scripts/e2e-stage.tests.ps1        # tests for how those stages run the app, over a fake one (offline)
pwsh scripts/dependency-files.tests.ps1 # tests for the dependency-file warning, over throwaway git repos (offline)

# Dependency review: before the gate builds a PR that changes a lockfile, a requirements.txt or an Infra digest pin; reads diffs, tarballs and wheel listings, never installs or runs them
pwsh scripts/review-deps.ps1 origin/main <pr-head> > review.md   # exit 1 on any STOP; -AllowYoung <pkg or image> is the human's call, for a security fix only
pwsh scripts/review-deps.tests.ps1      # its tests, over real bump commits; network tests skip offline
pwsh Infra/scripts/wheel-pth.tests.ps1  # the .pth check lock.ps1 and review-deps share, over wheel fixtures

# audio.cpp options: run against the running container when adding a TTS model or moving the audio.cpp pin; only reads
pwsh Infra/scripts/audiocpp-options.ps1        # exit 1 names any option the app sends that the server doesn't declare
pwsh Infra/scripts/audiocpp-options.tests.ps1  # its tests (offline)
```

Which credentials the dev machine may hold, and where: `docs/agents/dev-machine-credentials.md`.

## Finishing work

When the work is done and `pwsh scripts/check.ps1` passes (and `review-deps` has no STOP, for a PR that changes a dependency file), push the branch and open its PR (`Closes #N`) in the same turn, without asking. This is standing permission, so don't end a turn on "Want me to push and open the PR?". Once the PR is open nothing is left for you. The user merges, then runs `git tidy` (main, pull, delete merged branches and their worktrees), so don't offer to tidy up.

A PR that changes the UI carries before and after screenshots. Open it first, then run `gh pr edit <n> --attach './after.png#<alt text>'`: the T3 Code PR tools take no attachments. If that fails, check which images the body already has before rerunning. The repo is public, so shoot only the tool workspace's Gutenberg books (the `verify` skill), never the owner's Workspace.

## Architecture

### .NET App (`src/Read2Me.App`)

- **Framework**: ASP.NET Core 11 API host, `Program.cs` → `Startup.cs` (`ConfigureServices` / `Configure`)
- **Surface**: agent API endpoints (`Api/`; `GET /openapi/v1.json` is the contract, ADR 0017), the `/hubs/live` SignalR hub (`Live/`), `/workspace`, and the web bundle at `/app`. Before calling or changing an endpoint or the hub, read `docs/agents/api/README.md`, then only the part for that area
- **UI**: the web app (`src/Read2Me.Web`, not part of the .NET solution) is a thin client over the agent API and the live hub. Before changing it, read `docs/agents/web/README.md`, then only the parts it names for your change
- **Data model**: entity schema reference in `src/Read2Me.Data/datamodel.md`

### AI Infrastructure (`Infra/`)

Containerized services orchestrated via `Infra/docker-compose.yml` (check ports and startup commands there when changing service integration). RTX 3070 (8 GB VRAM) — only one GPU-resident container at a time; the CPU-only containers (whisper, minilm-l6, mpnet-base-v2) can run beside it. Host 32 GB RAM; llama mlocks its weights inside the WSL2 VM, so `.wslconfig` must set `memory=16GB` (sizing and the host-memory trap: `Infra/README.md`, "Host / WSL memory"). `Infra/README.md` holds the service details; link to it rather than restating them.

| Container | Port | Role |
|-----------|------|------|
| `read2me-llama` | 8080 | LLM — character extraction, script classification. OpenAI-compatible API. |
| `read2me-audiocpp` | 8004 | TTS + voice design — audio.cpp runtime serving the Breeze TTS model (`POST /v1/audio/speech`) |
| `read2me-whisper` | 9000 | CPU-only Whisper.CPP transcription for accuracy scoring |
| `read2me-minilm-l6` | 8200 | Semantic similarity — MiniLM-L6 (`POST /similarity`) |
| `read2me-mpnet-base-v2` | 8201 | Semantic similarity — MPNet-Base-v2 (`POST /similarity`) |
| `read2me-proxy` | all five | Publishes every port above and refuses browser requests (`Infra/README.md`, "Browser requests"). The services sit on internal networks with no egress (`Infra/README.md`, "Container egress"; `Infra/scripts/egress-check.ps1`) |

**audio.cpp** (ADR 0010) serves Breeze, the only TTS model (ADR 0021), through the `breeze` entry in `Infra/audiocpp/server.json`, which serves both areas; each provider config's `ModelId` names an entry. It keeps one model resident and switches on request, like llama autoload — the first request after a switch takes 9–31 s. Paragraph TTS clones from a voice's reference audio; voice design works from a text description. `server.json` is read at container start, so restart `audiocpp` after editing it. Its GGUFs share `GGUF_MODELS_DIR` with llama, one folder per model. Breeze is research/non-commercial, output included: personal use only. Details, the options check and how to add a model: `Infra/README.md`.

**llama.cpp** is upstream `b13056`. Switch model without restart via autoload — name the target model in an inference request; `--models-max 1` evicts the loaded model:
```bash
curl http://localhost:8080/v1/chat/completions -d '{"model":"qwen-28b","messages":[{"role":"user","content":"hi"}],"max_tokens":1}'
```
Probe the loaded preset with `GET /v1/models` (each item's `status.value` is `unloaded`/`loading`/`loaded`).
Model presets defined in `Infra/llama/config/models.ini`. The app uses `qwen-28b` (thinking budget 4096) through two LLM configs — attribution (thinking off, the active config) and thinking (the chain's final step); why and how: `Infra/README.md`, "Attribution preset". It also uses `gemma-12b` when an LLM config with the opt-in Chapter attribution prompt style names it (ADR 0013; `Infra/README.md`, "Chapter-pass preset").

GGUF model files live in `Infra/models/` by default (bind-mounted, not committed). Override the host directory with `GGUF_MODELS_DIR` in `Infra/.env` to share GGUFs across projects; container path stays `/models`. `qwen4-35b` alone loads from `/llm-models`: the same folder, or a faster Docker volume when `Infra/.env` turns it on (`Infra/README.md`, "Load `qwen4-35b` from a Docker volume"). That volume may belong to another project: never write to, prune or remove it. Whisper's `ggml-base.en.bin` stays in `Infra/models/`.

### Data Flow

User imports epub/text → LLM attributes dialog items to Characters → TTS synthesises audio per ParagraphItem → Whisper transcribes for WER/semantic accuracy check → items assembled into `.m4b` audiobook with chapter markers and cover art.

## Agent skills

**Dependency PRs**: run the `review-deps` skill (`.claude/skills/review-deps/`) before anything restores, builds or merges one.

### Issue tracker

Issues and specs (PRDs) live as GitHub issues on `deangaddie/ReadToMe` (public), driven with `gh`. `.scratch/completed/` and `.scratch/not-implemented/` remain as local-only history. Every implementation issue gets its own PR and closes when it merges, even inside a wider spec. See `docs/agents/issue-tracker.md`.

### Triage labels

The five default roles, each label named as its role (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`).

### Domain docs

Single-context: `CONTEXT.md` (an index; the glossary itself is split by area into `context/*.md`) + `docs/adr/` at repo root. Read the index before architecture work, then only the area files you're touching. See `docs/agents/domain.md`.
