# Infra

Docker infrastructure for ReadToMe AI services.

The standalone local service console is documented in
[ContainerHealth/README.md](ContainerHealth/README.md). It links the locked setup/start,
target override, deterministic verification, and live acceptance workflows without
duplicating the service contracts below.

## Structure

```text
Infra/
├── docker-compose.yml          # All AI service containers
├── docker-compose.model-volume.yml # Opt-in: qwen4-35b from a Docker volume (see Load qwen4-35b from a Docker volume)
├── docker-compose.warmup.yml   # Model-cache warm-up services (see Model cache warm-up)
├── warmup.ps1                  # Runs every warm-up service
├── .env.example                # GGUF_MODELS_DIR override, model-volume opt-in → copy to .env
├── Dockerfile.llama            # llama.cpp server (upstream b13056, multi-model preset)
├── Dockerfile.whisper          # Whisper.CPP server (CPU)
├── Dockerfile.minilm-l6        # Semantic similarity (MiniLM-L6)
├── Dockerfile.mpnet-base-v2    # Semantic similarity (MPNet-Base-v2)
├── llama/
│   ├── entrypoint.sh           # Starts llama-server with model presets
│   └── config/
│       └── models.ini          # Model preset definitions
├── audiocpp/
│   ├── server.json             # audio.cpp model entries (Breeze)
│   └── app-options.json        # The options the app sends each entry (see audio.cpp, Options check)
├── minilm-l6/, mpnet-base-v2/  # Similarity servers (app.py + locked requirements)
├── scan-accepted.yaml          # Accepted scan findings (see Security sweep)
├── proxy/
│   └── nginx.conf              # read2me-proxy: the published ports (see Container egress)
├── scripts/                    # lock.ps1 (requirements locks; wheel-pth.ps1 fails it on a new .pth), refresh-pins.ps1 (base-image digests), scan-images.ps1 (image scan), egress-check.ps1 (no service egress), audiocpp-options.ps1 (audio.cpp declares the options the app sends)
├── ContainerHealth/            # Standalone service dashboard (see its README)
├── models/                     # GGUF files unless GGUF_MODELS_DIR is set, Whisper model + its sha256 manifest
├── cache/                      # Similarity model caches, filled by warm-up (git-ignored)
└── logs/                       # llama logs (git-ignored)
```

## Services

| Service              | Container                   | Port | Purpose                                                          |
| -------------------- | --------------------------- | ---- | ---------------------------------------------------------------- |
| llama.cpp            | `read2me-llama`             | 8080 | LLM — character extraction, script classification                |
| audio.cpp            | `read2me-audiocpp`          | 8004 | TTS + voice design — Breeze (ADR 0010, ADR 0021)                 |
| Whisper.CPP          | `read2me-whisper`           | 9000 | CPU-only transcription for WER                                   |
| MiniLM-L6            | `read2me-minilm-l6`         | 8200 | Semantic similarity — MiniLM-L6-v2                               |
| MPNet-Base-v2        | `read2me-mpnet-base-v2`     | 8201 | Semantic similarity — all-mpnet-base-v2                          |

On first run against a new workspace (no `app.db` yet) the app seeds configs at these ports and makes one per service active. The LLM configs are two qwen-28b configs (attribution and thinking) and the gemma-12b Chapter config, with `[gemma-12b · Chapter]` as the attribution chain. TTS and voice design get Breeze, transcription gets Whisper, and similarity gets MPNet (no MiniLM config is seeded). Edit them under Settings afterwards. An existing `app.db` is never touched (`DefaultServiceConfigSeeder`).

### Health checks

Every service defines its Docker health check in its image, except audio.cpp,
which runs the upstream image unchanged and defines it in `docker-compose.yml`. Docker runs the
container URL from inside the container; use the host URL for a manual check
from the machine running Compose. Every host port is published by `read2me-proxy`, bound to
`127.0.0.1` (see [Container egress](#container-egress)). The llama, audio.cpp and Whisper probes use `curl --fail` (any status below 400);
the semantic probes require exactly `200`.

| Service | Docker probe inside container | Manual probe from host |
| --- | --- | --- |
| llama.cpp | `GET http://localhost:8080/health` | `http://127.0.0.1:8080/health` |
| audio.cpp | `GET http://localhost:8080/health` | `http://127.0.0.1:8004/health` |
| Whisper.CPP | `GET http://127.0.0.1:8080/health` | `http://127.0.0.1:9000/health` |
| MiniLM-L6 | `GET http://localhost:8200/docs` | `http://127.0.0.1:8200/docs` |
| MPNet-Base-v2 | `GET http://localhost:8201/docs` | `http://127.0.0.1:8201/docs` |

The semantic services use FastAPI's generated Swagger UI at `/docs` as their
Docker liveness probe; they do not expose a separate `/health` route. Because
their models load before the server starts accepting requests, a successful
probe also confirms model initialization. Check Docker's current view with
`docker compose ps`.

## GPU / VRAM note

Configured for RTX 3070 (8 GB VRAM). GPU-resident services cannot generally run together at this VRAM budget. CPU-only Whisper and the semantic-similarity services can run alongside a GPU service.

| Container                   | When to run                                      |
| --------------------------- | ------------------------------------------------ |
| `read2me-llama`             | LLM tasks (script processing)                    |
| `read2me-audiocpp`          | Paragraph TTS and voice design                   |
| `read2me-whisper`           | CPU transcription for WER                        |
| `read2me-minilm-l6`         | Semantic similarity (no GPU — CPU only)          |
| `read2me-mpnet-base-v2`     | Semantic similarity (no GPU — CPU only)          |

> **Note:** Whisper.CPP and the semantic similarity containers are CPU-only and can run alongside `read2me-audiocpp`.

## Host / WSL memory

The host has **32 GB RAM** (31.7 GiB visible). Docker Desktop runs the containers in a WSL2 VM, and llama
**mlocks** its weights inside that VM (`load-mode = mlock`, `IPC_LOCK` + unlimited `memlock`), so the VM must
hold the whole CPU-offloaded part of the model. `qwen-28b` (n-cpu-moe 30) takes ≈ 12.5 GiB of the VM once loaded.

Set the VM size explicitly in `C:\Users\<user>\.wslconfig`:

```ini
[wsl2]
memory=16GB
swap=4GB
```

16 GB is the smallest size that keeps ≥ 2 GiB of the VM available through a cold load, a thinking-off replay
of the 41 attribution fixtures and a thinking-on pass (measured minimum 2.17 GiB; 17 GB leaves 3.1 GiB).
If llama dies mid-run or is OOM-killed, raise it to 17 GB. A VM out of memory kills llama's child process
**silently**. Evidence: `.scratch/completed/llm-model-upgrade/issues/24-apply-the-preset.md`.

Apply a change with `wsl --shutdown`, then restart Docker Desktop (llama comes back on its own:
`restart: unless-stopped`). Check it with
`docker exec read2me-llama sh -c "grep -E 'MemTotal|MemAvailable' /proc/meminfo"`.

**Host-memory trap:** mlock pins pages only inside the guest; Windows can still page out its own apps. While
attribution runs, the host's available memory sits around 7.5 GB with a quiet desktop. Watch the host's
`Available MBytes` and pagefile use, not free RAM alone, and close browsers or games during long runs if it
falls toward 1 GiB.

## Container egress

No runtime service needs the network beyond the host: every model is mounted read-only, and downloads go through the [warm-up](#model-cache-warm-up) file. Two layers keep them in:

- **DNS.** The `*hardened` anchor sets `dns: 127.0.0.1`, so no external name resolves.
- **Routes.** Each of the five services sits on its own `internal: true` network with no `ports:`. An internal network gives a container no default route, so even a connection to an IP literal fails with "Network is unreachable".

An internal network also binds no host port. **`read2me-proxy`** (an nginx HTTP proxy, `proxy/nginx.conf`) carries them instead. It is the only container on an ordinary bridge (`edge`), joins all five internal networks, and publishes the same `127.0.0.1` ports. Each port forwards to its service:

| Host port | Upstream |
| --- | --- |
| 8080 | `llama:8080` |
| 8004 | `audiocpp:8080` |
| 9000 | `whisper:8080` |
| 8200 | `minilm-l6:8200` |
| 8201 | `mpnet-base-v2:8201` |

- The app, ContainerHealth and the Docker health checks see the same ports as before.
- The proxy resolves each upstream per request through Docker's DNS (`127.0.0.11`), so a stopped service never stops it starting or serving the others. A port whose service is down drops the connection without an answer (nginx's own 502 and 504 become `444`), and the proxy logs `could not be resolved`. The Setup check and ContainerHealth read that as "not running"; an error status always comes from the service itself.
- The proxy's read and send timeouts are 900 s, because a llama model switch and an audio.cpp busy period are long and silent. Buffering is off both ways and there is no body limit, so tokens stream out as they arrive and audio of any size streams in.
- Every service `depends_on` the proxy, so `docker compose up -d <service>` starts it too. The app starts containers with `docker start`, which skips `depends_on`, so it starts the proxy for you first whenever it starts or restarts a service (Full check, Preflight, the AI services Start and Restart), and never stops it. The Setup check has a `read2me-proxy` row, and names the proxy when a service runs but its port doesn't answer. Without the app, run `docker compose up -d proxy`.
- The proxy is pinned by digest and runs under `*hardened`, with nginx as the entrypoint. The image's entrypoint scripts would rewrite `/etc/nginx`, which is read-only. `scripts/refresh-pins.ps1` refreshes the digest and `scripts/scan-images.ps1` scans it.

### Browser requests

The services have no authentication, and llama.cpp answers any website's `Origin` with credentials allowed, so a page you visit could run prompts, switch models and read the replies. The proxy refuses with a **403**, before the request reaches a service:

- any `Origin` header, the port's own and `null` included;
- any `Sec-Fetch-Site` other than `none` or `same-origin`, so a page on another `localhost` port (`same-site`) is refused too;
- any `Host` other than `localhost`, `127.0.0.1` or `[::1]`, whatever the port. This stops DNS rebinding, where a site points its own domain at 127.0.0.1.

The app, curl and scripts send neither header, so they pass. No web page may call these ports directly: go through the app or ContainerHealth, whose proxy accepts only its own page and then strips `Origin`. Two built-in pages still open but can't send: audio.cpp's web UI (`:8004/`) and the semantic services' `/docs` ("Try it out"), because their POSTs carry an `Origin`.

This covers ReadToMe's proxy only. Another project's container on the same port needs its own rule.

**After changing `proxy/nginx.conf`:** run `docker compose restart proxy`; nginx reads it at start.

### First start and checks

**First start after this layout lands:** run `docker compose down`, then `up`. A network can only become internal by being recreated.

**Check it.** Run `pwsh scripts/egress-check.ps1` after any compose or proxy change. It first sends each published port the web page requests above, which must all get 403, and a plain one, which must not; that part needs only the proxy. Then, for each running service, a throwaway probe joins that container's network namespace and tries TCP connections to public IPv4 literals. It runs the same probe from the proxy first, as a control that must connect: if it can't, the machine is offline and the result is inconclusive (exit 2). The check exits 1 if a port lets a web page's request through or any service gets out.

Two points are accepted:

- **Services can reach each other through the proxy.** A compromised service can connect to the proxy's listener for another service on its own network. That is the same reach the host already has, and the services hold no secrets.
- **The proxy keeps egress.** It sits on `edge`. Keep it minimal, first-party, digest-pinned and hardened.

`docker-compose.warmup.yml` stays on ordinary networks, because it is the approved download path. `docker build` is unaffected: `internal` applies only to the networks that running containers join.

**Offline flags.** As defence in depth, the services also refuse to fetch on their own, so neither guard depends on the other. `minilm-l6` and `mpnet-base-v2` set `HF_HUB_OFFLINE=1` and `HF_HUB_DISABLE_TELEMETRY=1`; the warm-up file sets neither, so it can still download. llama runs with `--offline`, which the router passes on to each model process it spawns, so autoload switching still works.

## Usage

```bash
# Start all services (only do this if VRAM budget allows)
docker compose up -d

# Start a single service
docker compose up -d llama

# Stop a single service
docker compose stop llama

# Rebuild (e.g. after changing a Dockerfile or entrypoint)
docker compose up -d --build

# Stop all
docker compose down

# Tail logs
docker compose logs -f

# Tail a specific service
docker logs -f read2me-llama
```

## Model cache warm-up

A cold `Infra/cache/` is an unbootable stack by design. Populate or refresh a
model cache with the standalone warm-up compose file before starting its
hardened service:

```bash
docker compose -f docker-compose.warmup.yml run --rm <service>
```

For example, `docker compose -f docker-compose.warmup.yml run --rm minilm-l6`
downloads the pinned MiniLM snapshot into `cache/minilm-l6`. Likewise,
`docker compose -f docker-compose.warmup.yml run --rm whisper` provisions the
pinned Whisper artifact in `models/`, verifying its source revision, SHA-256,
and byte length before an atomic replacement. Changing a model revision is
deliberately a two-step operation — update the pin, run its warm-up service,
then start the normal service. The MiniLM and MPNet revisions are pinned twice,
in the warm-up file and in `minilm-l6/app.py` / `mpnet-base-v2/app.py` (which
load with `local_files_only`), so a bump edits both and rebuilds the image.
Whisper's pin is `models/whisper-models.sha256`, which the warm-up reads. Do not merge this file with `docker-compose.yml`; the hardened stack's
DNS policy must be absent while a model is being downloaded.

## Security sweep

A sweep runs by hand at every pin refresh. `scripts/refresh-pins.ps1` ends by pointing here. `check.ps1` never runs it: the scan needs built images, network access for the vulnerability DB, and minutes per image.

1. **Move the pins.** Run `scripts/refresh-pins.ps1` and move the audio.cpp digest by hand (see [audio.cpp](#audiocpp-tts)). Relock with `scripts/lock.ps1 <service>` for each similarity service whose base moved (it skips versions younger than 7 days, its header says how a security fix overrides that, and it fails before installing on any `.pth` file the previous lock did not have), then rebuild with `docker compose up -d --build`.
2. **Scan.** Run `pwsh scripts/scan-images.ps1 -Compare ../.artifacts/scans/<last sweep date>`.
   - It scans every image in `docker compose config --images`, skipping (with a warning) any that is neither built nor pulled. It never builds.
   - Each image is `docker save`d to a tar, and a pinned Trivy scans the tar mounted read-only, so no Docker socket goes into a container.
   - The table is grouped by image, then source package. It has three sections: **fix available**, **no fix upstream**, and **accepted**.
   - It exits 1 only when a CRITICAL/HIGH finding has a fix and isn't accepted, or an image failed to scan.
   - Trivy's JSON goes to `.artifacts/scans/<yyyy-MM-dd>/<image>.json` (git-ignored). `-Compare` prints what's new and what's fixed against an earlier run.
   - `-Image <repository>` scans one image, `-Severity` widens past CRITICAL,HIGH, and `-All` ignores the accept list.
3. **Triage** each finding as **fix** (a digest, SHA, apt or lock bump), **accept**, or **escalate** (a tag or major bump, done by hand on its own branch). An accepted finding goes in `scan-accepted.yaml`, Trivy's `.trivyignore.yaml` format:
   - `id`, plus `purls` that scope it. Without a version (`pkg:deb/debian/libmount1`) an entry matches that distro's package in any version. With one (`pkg:deb/ubuntu/openssl@3.0.13-0ubuntu3.9`) it matches only that build, so it stops matching once the image moves on. Use that for an image we can't rebuild, like audio.cpp.
   - `statement` holds the reason and the review condition. Add `expired_at` when the review is a date.
   - Delete the entry when its condition is met. Accepted findings still print, so each one gets looked at again every sweep.
4. **No compilers.** `docker run --rm --entrypoint sh <image> -c "command -v gcc g++ cc make git"` prints nothing for the llama, whisper and similarity images.
5. **Check every AI path** on the rebuilt containers. Run `pwsh scripts/egress-check.ps1` first, then check these: health checks, an LLM request, a TTS generation per model, and a Whisper transcription. For similarity, compare the fixed pair below.

   ```bash
   curl -s localhost:8200/similarity -H "Content-Type: application/json" \
     -d '{"text1":"It was the best of times, it was the worst of times.","text2":"It was the best of times, it was the worst of times"}'
   ```

   Expect `0.9907906651496887` from MiniLM (8200) and `0.9855428338050842` from MPNet (8201). A different score with an unchanged model revision means the lock or base changed the maths.

**Cross-check (optional):** Docker Scout reads different advisory sources. It needs `docker login`. Run `docker scout cves --only-severity critical,high local://<image>`. Scout counts one row per source package and CVE, and Trivy one per binary package, so Scout's counts come out lower for the same issues.

## llama.cpp

Custom image built from `Dockerfile.llama` using upstream `ggml-org/llama.cpp` pinned at `b13056` (commit `d7e1e799b8d5c0c510b6656e079df62fe4f889ac`, 2026-12-07), the oldest release that runs Qwen4 (issue #593) and the build LocalLLM runs. It moved from `v0.5.0` (`b11146`), which replaced the TurboQuant KV-cache fork (`4503343`) after an A/B found the same speed, a VRAM fit, and no breakage (`.scratch/completed/llm-model-upgrade/research/14-bump-ab/STATUS.md`). It builds with `LLAMA_OPENSSL=OFF` and `LLAMA_CONNECT=OFF`, so the server can't fetch over HTTPS. Serves an OpenAI-compatible API (`/v1/chat/completions`, `/v1/models`).

The pin is frozen until there is a reason to move it: there is no update cadence or Dependabot entry. Before any bump, review the upstream changes between the two SHAs. Any change to networking, file I/O outside the model path, or build scripts blocks the bump, and a bump needs a replay A/B like ticket 14's.

Model presets are defined in `llama/config/models.ini`. Multiple models can be configured; only one is loaded at a time (`--models-max 1`). Switch without restart via **autoload**: name the target model in an inference request and the server evicts the currently loaded model to make room. (The request blocks until the new model finishes loading, then responds.)

```bash
# Autoload qwen-28b by naming it in a chat-completion request:
curl http://localhost:8080/v1/chat/completions \
  -d '{"model":"qwen-28b","messages":[{"role":"user","content":"hi"}],"max_tokens":1}'
```

> **Note:** `POST /v1/models` did **not** switch models on the old fork build (it 404ed) and is untested on upstream. Autoload (above) is the switch the app uses.

Probe which preset is currently loaded with `GET /v1/models` — each preset item carries a `status.value` of `unloaded`, `loading`, or `loaded`:

```bash
curl http://localhost:8080/v1/models
```

Nothing loads at container start: the first request that names a preset loads it.

### Attribution preset — `qwen-28b`

`qwen-28b` is the preset the app uses for every LLM task (attribution, discovery, voice plans and prompts, book
edits), except a Chapter-style attribution rung, which runs on `gemma-12b` (below; ADR 0013). It was chosen by the
llm-model-upgrade bench (`.scratch/completed/llm-model-upgrade/`, tickets 19–23) against the
ticket-05 ground-truth set:

- **Model:** `Qwen3.6-28B-REAP20-A3B-Q4_K_M.gguf`, 32000-token context, q8_0 K and V cache.
- **Speed settings:** `n-cpu-moe = 30`, `b = ub = 2048` — about 19 % faster attribution than the old `ub 512`
  preset (385 s against 480 s for the 41 fixtures), same quality. VRAM stays ≥ 0.6 GiB free.
- **Sampling fallback:** Qwen3.6 vendor values (temp 0.7, top-p 0.8, top-k 20, min-p 0, repeat 1.0). The app's LLM
  configs send temperature, top-p and presence per mode (see below).
- **`reasoning-budget = 4096`:** caps thinking when a request turns it on. It removes thinking runaways (the
  unbounded preset hit the 8192-token cap about once per 2 runs) at unchanged quality; thinking-off requests are
  unaffected. The cap also applies to voice plans and thinking-on discovery, which measured 1.1k–3.9k thinking
  tokens.
- **Cold load:** 62–75 s, inside the app's 300 s model-switch limit.

The app runs it through two LLM configs on the same preset, so escalating to the thinking step needs no reload:

| Config | Thinking | temp / top-p / presence | Role |
| --- | --- | --- | --- |
| Qwen 28b – attribution | off | 0.7 / 0.8 / 1.5 | attribution step 1; the active config (discovery, voice, book edits) |
| Qwen 28b – thinking | on | 1.0 / 0.95 / 1.5 | attribution chain's final step |

Both set MaxTokens 8192, batch 4, Full prompt style, with self-consistency off. A chain of attribution → thinking is
available, but the seeded chain is the single `[gemma-12b · Chapter]` rung (below).

### Chapter-pass preset — `gemma-12b`

`gemma-12b` is for the opt-in Chapter attribution prompt style ([ADR 0013](../docs/adr/0013-chapter-pass-attribution-opt-in.md)). It is
a verbatim copy of the attribution-options spike's `gemma-12b-bench`: `gemma-4-12B-it-qat-UD-Q4_K_XL.gguf`, 16384
context (the whole chapter so far fits; the app front-trims longer chapters), `b 2048 / ub 1024`, all layers on the
GPU. Its sampling (temp 1.0, top-p 0.95, top-k 64, repeat-penalty 1.0, which overrides `[*]`'s 1.1) is only the
fallback: the Chapter style forces temperature 0, thinking off and a small `max_tokens` on every request, and
constrains the answer with a GBNF `grammar`.

- **Why 16k context:** a chapter pass sends the whole chapter so far plus 4 paragraphs of look-ahead on every
  request, so the context must hold a typical chapter. Longer chapters are front-trimmed in halves by the app's
  40 000-character prompt budget, which is sized for this 16k preset (about 10–12.5k tokens, with room for the
  48-token answer).
- **Model swap per phase:** the recommended chain is the single rung `[gemma-12b · Chapter]`; unknowns go to manual
  review, because a `qwen-28b` escalation rung added more wrong names than right ones (ADR 0013). With a second rung,
  the escalation walk runs the Chapter rung over the whole drained queue before it escalates anything, so a queue drain
  costs one switch to `gemma-12b` and, if any line came back `Unknown`, one switch back to `qwen-28b` (each a cold
  load through autoload; `qwen-28b` takes 62–75 s), not one per chapter. Another LLM task during a chapter pass (voice plans, discovery, a test
  send on `qwen-28b`) switches the model away and loses the prompt cache; that costs speed, not correctness.

### Qwen4 option — `qwen4-35b`

`qwen4-35b` (issue #593) is Qwen4-35B-A3B, Unsloth `UD-Q4_K_XL`, offered beside `qwen-28b`: any LLM config can
name it, and the LLM settings page's **Get models** lists it. No seeded config uses it yet. Whether it should replace
`qwen-28b` is for the benchmark (attribution bench, book-edit live evals), not this preset. Its settings come from
LocalLLM's measured `qwen4-35b` preset (that repo's `docs/research/173-qwen4-strata.md`):

- **Two shards:** 23 GB of weights plus a 10.7 GB n-gram table in shard 2. The preset names shard 1, and llama
  loads shard 2 from beside it. Files and hashes: [models/README.md](models/README.md#required-files).
- **`load-mode = mmap`**, overriding `[*]`'s `mlock`: weights plus table (~36 GB) exceed any VM this host can give,
  so they can't be locked. The page cache is reclaimable, so memory pressure costs speed (pages re-read from disk),
  not an OOM kill.
- **`--fit` places the experts** (`fit-target = 512` MiB of VRAM kept free). No `ngl`, `n-cpu-moe` or
  `override-tensor`: at b13056 auto-fit gives up when a tensor override is set. `moe-cache-mib = 0`; no MTP (37 %
  slower on an 8 GB card).
- 32000 context, `b = ub = 1024`, `reasoning-budget = 4096` as `qwen-28b` (ADR 0011). Sampling fallback is Qwen's
  thinking-mode defaults (temp 1.0, top-p 0.95, top-k 20, presence 0); the app's LLM configs send their own.
- **Cold load: 236–269 s from a Windows folder** (the default) with the WSL VM at 26 GB (2026-12-11), close to the
  app's 300 s model-switch budget (`AiWatchdog:ModelLoadBudgetSeconds`). Raise that budget in
  `appsettings.Local.json` if a switch to `qwen4-35b` times out, or load it
  [from a Docker volume](#load-qwen4-35b-from-a-docker-volume): **22–91 s** cold and 5–13 s cached (2026-12-27, same
  VM), which needs no raise at that VM size. Neither is measured at the documented 16 GB VM, where both are likely slower.

Checked through the app on b13056 (26 GB VM): an autoload switch from `gemma-4b`, discovery with thinking off and
on, and Full-style attribution of a *Pride and Prejudice* chapter (about 4 s a paragraph). Direct requests confirmed
`enable_thinking` on and off, a `json_schema` answer, a GBNF `grammar` answer and the streamed `timings` shape.
Decode measured 17 tok/s on a short answer.

#### Load `qwen4-35b` from a Docker volume

By default `qwen4-35b` loads from the `GGUF_MODELS_DIR` folder, like every other model, and needs no setup. On
Windows, copying its two files into a Docker volume makes it much faster. LocalLLM measured the same files on the
same machine and llama.cpp build (medians of three runs; 128K context, vision on, 26 GB VM):

| | Windows folder (default) | Docker volume |
| --- | --- | --- |
| Cold load | 207 s | **23 s** |
| Load again after a restart | 209 s | **7 s** |
| Generation, tok/s | 24.3 | **33.5** |
| Prompt reading (4K prompt), tok/s | 638 | **707** |

With ReadToMe's own preset (32000 context, no vision, 26 GB VM, 2026-12-27) the volume gave cold loads of 91, 39 and
22 s, loads after a restart of 13, 7 and 5 s, and a switch from `gemma-4b` in 6.5 s with the files still cached, against 236–269 s cold from the
folder. The cold runs emptied the VM's cache but not Windows' own, so the first, 91 s, is the closest to a freshly
booted PC.

A Windows folder reaches the VM over a slow file share, and its cached pages are dropped whenever the model unloads,
so every model switch starts cold. A volume lives on the VM's own disk, and its pages stay
cached after an unload, as far as the VM's memory allows. The cost is disk space: a
volume holds its own 36 GB copy. On Linux the default folder is already on a native disk, so expect little gain.

**1. Have a volume with the files in it.** It must hold both shards at its root, under their original names, readable
by any user (llama runs as uid 10001):

```text
Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf
Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf
```

- **You already have one** (from another project, say): use it as it is and go to step 2. If the files sit in a
  subfolder or have other names, change the `model =` path under `[qwen4-35b]` in `llama/config/models.ini` to
  match; the volume's root is `/llm-models`.
- **You use LocalLLM:** its `Infra/llama/Update-ModelVolume.ps1` creates and fills `llm-models`, the default name.
- **Otherwise, make your own.** Build the llama image first (`docker compose build llama`), replace
  `D:/Dev/LLMModels` with the folder holding the two shards, and run each line:

  ```bash
  docker volume create read2me-models
  docker run --rm --user root --network none --entrypoint sh -v D:/Dev/LLMModels:/src:ro -v read2me-models:/dst read2me-llama -c "cp /src/Qwen4-35B-A3B-UD-Q4_K_XL-0000?-of-00002.gguf /dst/ && chmod 0444 /dst/*.gguf && sha256sum /dst/*.gguf"
  ```

  Check the two hashes against [models/README.md](models/README.md#required-files).

**2. Turn it on** in `Infra/.env`:

```ini
COMPOSE_PATH_SEPARATOR=;
COMPOSE_FILE=docker-compose.yml;docker-compose.model-volume.yml
# Only when the volume isn't called llm-models:
LLM_MODELS_VOLUME=read2me-models
```

**3. Recreate the container** from `Infra/`: `docker compose up -d llama`. Check what it sees with
`docker exec read2me-llama ls -l /llm-models`.

To go back, remove those lines and run step 3 again.

- **The volume must exist.** With the lines in `.env` and no such volume, `docker compose up` stops with
  `external volume "…" not found`. Compose never creates it.
- **ReadToMe only reads it.** The mount is read-only, and the volume is `external`, so `docker compose down -v` leaves
  it alone. A volume another project fills is that project's: don't write to, prune or remove it from here.
- **Only `qwen4-35b` uses it.** Every other preset, and audio.cpp, stays on `GGUF_MODELS_DIR`.
- **`docker compose -f docker-compose.yml …` ignores `COMPOSE_FILE`,** so an `up` run that way puts llama back on the
  folder.

### All presets

| Preset | Model file | Context |
| --- | --- | --- |
| `qwen-28b` | `Qwen3.6-28B-REAP20-A3B-Q4_K_M.gguf` | 32000 |
| `qwen4-35b` | `Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf` (+ shard 2) | 32000 |
| `qwen-9b` | `Qwen3.5-9B-UD-Q4_K_XL.gguf` | 8096 |
| `qwen-4b` | `Qwen3.5-4B-UD-Q4_K_XL.gguf` | 8096 |
| `gemma-12b` | `gemma-4-12B-it-qat-UD-Q4_K_XL.gguf` | 16384 |
| `gemma-12b_QAT` | `gemma-4-12B-it-qat-UD-Q4_K_XL.gguf` | 8096 |
| `gemma-4b` | `gemma-4-E4B-it-UD-Q4_K_XL.gguf` | 8096 |
| `lamma-3.1-8b` | `Llama-3.1-8B-Instruct-Q6_K.gguf` | 16000 |
| `lamma-3.2-3b` | `Llama-3.2-3B-Instruct-Q8_0.gguf` | 16000 |

The app uses `qwen-28b`, and `gemma-12b` when an LLM config with the Chapter prompt style names it; `qwen4-35b` is
an opt-in alternative (above); the other small presets are kept for experiments. The bench's other presets
(Gemma 4 26B, Qwen3.6-35B MTP, Nemotron, Ornith) were removed on 2026-09-30; they are archived in
`.scratch/completed/llm-model-upgrade/research/models.ini.bench-2026-09-30`.

GGUF files go in the models directory (`GGUF_MODELS_DIR`, see [models/README.md](models/README.md)); they are bind-mounted, not built in. Only `qwen4-35b` can come from a [Docker volume](#load-qwen4-35b-from-a-docker-volume) instead. Example:

```bash
pip install huggingface-hub
huggingface-cli download <repo> --local-dir ./models
```

- `IPC_LOCK` capability + unlimited `memlock` to keep model in RAM (size the WSL VM for it: see [Host / WSL memory](#host--wsl-memory))
- GPU layers offloaded via `ngl = 999` in the GPU presets (`qwen-4b` sets `ngl = 0` and runs on CPU; `qwen-28b` and `gemma-12b_QAT` keep some MoE layers on CPU with `n-cpu-moe`)
- Logs bind-mounted to `./logs`

Port `8080`.

## audio.cpp (TTS)

`read2me-audiocpp` runs [audio.cpp](https://github.com/0xShug0/audio.cpp), a C++/ggml runtime, and serves Breeze TTS 2, the only model the app uses for paragraph TTS and voice design (ADR 0010, ADR 0021). Port `8004` on the host, `8080` in the container.

The upstream image `ghcr.io/0xshug0/audio.cpp:full-cuda12` runs unchanged — no Dockerfile of our own — pinned by its amd64 digest on the `image:` line in `docker-compose.yml`. `scripts/refresh-pins.ps1` covers the python, CUDA and ubuntu Dockerfile bases but not this image, so bump this pin by hand: resolve the tag (`docker buildx imagetools inspect ghcr.io/0xshug0/audio.cpp:full-cuda12`), rewrite the digest, restart, run the [options check](#options-check), and check each model still generates.

### Models — `audiocpp/server.json`

| Model id | Family | Task | Used by | GGUF under `GGUF_MODELS_DIR` |
| --- | --- | --- | --- | --- |
| `breeze` | `breeze_tts` | `tts` | Breeze paragraph TTS and voice design | `Breeze-TTS-2-GGUF/breeze-tts-2-q8_0.gguf` |

Each provider config's `ModelId` names its entry; the id above is the default in both areas. Task `tts` also clones: with the same request and seed, its output was byte-identical to a `clon` entry's (#729), and one entry means no reload between speech and voice design. The Q8_0 GGUFs come from the Hugging Face repo `audio-cpp/audio.cpp-gguf`, one folder per model — keep the folder when downloading:

```bash
huggingface-cli download audio-cpp/audio.cpp-gguf --include "Breeze-TTS-2-GGUF/*q8_0.gguf" --local-dir <GGUF_MODELS_DIR>
```

- **Read at startup.** An added or edited entry goes live only after `docker compose restart audiocpp`.
- **Updating from `breeze-q8` and `breeze-design`.** Those two entries became `breeze` (#729). Run `docker compose restart audiocpp` after updating. The app renames the id itself in configs on `localhost:8004` or `127.0.0.1:8004`. For an audio.cpp server elsewhere, change its `server.json` and the config together.
- **Lazy load, one resident** (`lazy_load: true`, `max_loaded_models: 1`, no idle unload). A request naming another model loads it and evicts the current one; that first request takes 9–31 s. Probe with `GET /v1/models`: each `data[]` item carries a `loaded` boolean (not llama's `status.value`).
- **A missing GGUF does not fail startup.** `/v1/models` still lists the entry with `loaded: false`, and a request for it returns 500 `model path does not exist`.
- **Busy.** A request for a *different* model while one is generating gets an immediate 503 `server_busy`; requests for the same model queue. The app's TTS gate sends one request per endpoint at a time; within it, the client retries a 503 after 2, 4 and 8 s before reporting Busy.
- **Inline reference cap.** audio.cpp refuses an inline reference over 5 MiB, which is the byte bound of the app's Reference Limit (`ReferenceLimit` in `Read2Me.Services.Audio`).

### Request

`POST /v1/audio/speech`, JSON `{ model, input, voice_ref?: { type: "base64", data }, reference_text?, options: { … } }`. Every `options` value is a **string**. The response is a WAV at the model's native rate; the app normalises it to Canonical WAV.

- **Breeze** clone sends the voice transcript as `reference_text` and the item's voice instructions as `options.instruct` (omitted when empty), with `guidance_scale` 3 when instructed and 1 when not. Breeze design sends the design prompt as `options.instruct` and no reference. Upstream still accepts the old name `instruction`, with identical output.
- **The transcript is required.** With reference audio and no `reference_text`, Breeze answers 500 ("BreezeTTS clone requires reference_text"). The app falls back to the voice-design sample text, and with neither it sends nothing and tells the user to add the voice's transcript.
- Every request carries a random `seed` unless the config pins one — audio.cpp's default is a fixed 0, which would make a WER retry repeat the same take.

### Options check

```bash
pwsh scripts/audiocpp-options.ps1         # exit 1 names any option the running server doesn't declare
pwsh scripts/audiocpp-options.tests.ps1   # its tests, offline
```

It compares `audiocpp/app-options.json`, the options the app sends each `server.json` model, with `GET /v1/models?include_params=true`. It only reads: no audio, no model load. Run it when adding a model or moving the audio.cpp pin. A unit test (`AudioCppAppOptionsTests`) fails when `app-options.json` and the clients disagree.

### Adding a TTS model

The model must follow delivery cues and perform sounds in brackets (ADR 0021), so try both by hand first, and check its licence.

1. Put its GGUF in its own folder under `GGUF_MODELS_DIR`.
2. Add its entry to `audiocpp/server.json`, one per GGUF, and restart `audiocpp`.
3. In the app, for each area it serves (paragraph TTS, voice design): a service type, a settings record whose `ModelId` defaults to the entry, a client registered under the type, and its schema in `ProviderSettingsSchema.cs`. `DefaultServiceConfigSeeder` if new installs should get it.
4. List the options its clients send in `audiocpp/app-options.json`, extend `AudioCppAppOptionsTests` to its clients, and run the options check.
5. Add the model to `AUDIOCPP_MODELS` in `ContainerHealth/src/service-adapter.ts`, and its request shape if it differs.
6. Generate a paragraph with and without a cue, one with a bracketed sound, and a voice design. Update the table above, and [VRAM](#vram) if it peaks higher.

### VRAM

With Breeze generating paragraph-sized requests, GPU memory in use peaked at 5.9 GB on the RTX 3070 (the whole card), so the 8 GB card has no room for llama beside it. Keep requests paragraph-sized.

### Licences

The audio.cpp runtime is Apache-2.0. **Breeze TTS 2 weights are BreezeBlue research/non-commercial, and the licence covers the audio they produce: personal use only.** No model is left for commercial use (ADR 0021). Cloning a real person's voice needs their consent.

### Removing the GGUFs of removed models

The app used VoxCPM2, Chatterbox and Qwen3 TTS until ADR 0021. Nothing reads these folders under `GGUF_MODELS_DIR` any more:

- `VoxCPM2-GGUF`
- `Chatterbox-GGUF`
- `Qwen3-TTS-12Hz-1.7B-Base-GGUF`
- `Qwen3-TTS-12Hz-1.7B-VoiceDesign-GGUF`

You can delete them to free the disk space. Check first that no other project uses them, because `GGUF_MODELS_DIR` may be shared. No script deletes them. Keep `Breeze-TTS-2-GGUF`.

### Removing the native TTS containers

Before ADR 0010 each model ran in its own Python container (`chatterbox`, `chatterbox-turbo`, `qwen3-tts`, `qwen3-tts-base`, `voxcpm2`). The app migrates stored configs itself (localhost configs on 8000/8003/8100/8101 move to 8004; Chatterbox Turbo configs are deleted). On a machine that ran the old containers, remove the leftovers by hand from `Infra/`:

```bash
docker rm -f read2me-chatterbox read2me-chatterbox-turbo read2me-qwen3-tts read2me-qwen3-tts-base read2me-voxcpm2
docker image rm read2me-chatterbox read2me-chatterbox-turbo read2me-qwen3-tts read2me-qwen3-tts-base read2me-voxcpm2
docker volume rm infra_voxcpm2_uploads
```

Then delete `cache/chatterbox`, `cache/chatterbox-turbo`, `cache/qwen3`, `cache/qwen3-base` and `cache/voxcpm2`.

## Whisper.CPP (CPU)

`read2me-whisper` is a CPU-only, hardened Whisper.CPP `v1.8.5` server on port
9000. Before its first start, provision the exact pinned `base.en` artifact
through the shared model warm-up flow:

```powershell
docker compose -f docker-compose.warmup.yml run --rm whisper
docker compose up -d whisper
```

The warm-up verifies the model's immutable source revision, SHA-256 and byte
length before atomically placing `models/ggml-base.en.bin`. The service mounts
that one file read-only, runs as uid/gid 10001, has a read-only root filesystem
with writable `/tmp`, and deliberately has no model cache, runtime download
path, GPU reservation, or outbound DNS route. It becomes healthy only after the
model loads; use its upstream `POST /inference` endpoint with the Read2Me
Canonical WAV protocol.

## Semantic Similarity — MiniLM-L6 and MPNet-Base-v2

Two CPU-only sentence-transformer containers for semantic verification of TTS output. Both expose the same API.

| Container               | Port | Model               |
| ----------------------- | ---- | ------------------- |
| `read2me-minilm-l6`     | 8200 | `all-MiniLM-L6-v2`  |
| `read2me-mpnet-base-v2` | 8201 | `all-mpnet-base-v2` |

| Method | Path           | Purpose                                     |
| ------ | -------------- | ------------------------------------------- |
| POST   | `/similarity`  | Cosine similarity between two strings       |

Request body:

```json
{ "text1": "...", "text2": "..." }
```

Response:

```json
{ "similarity": 0.91 }
```

Similarity is cosine score in `[0,1]`. Higher = semantically closer. Used by the app's Semantic Rescue step: when WER fails, this score determines whether the clip is rescued (threshold configurable per service in app settings).
