# models/

Local model storage for the llama.cpp, audio.cpp and Whisper.CPP containers. Files here are bind-mounted into the containers at `/models`.

Model files (`.gguf`, `.bin`, etc.) are excluded from git — this folder exists only to hold them on disk.

## GGUF location

The GGUF directory mounted into `llama` and `audiocpp` is configurable so the files can be shared with other projects. Set `GGUF_MODELS_DIR` in `Infra/.env` (see `Infra/.env.example`); it defaults to `./models` when unset. The container path is always `/models` (and, for `qwen4-35b` only, `/llm-models` as well), so `llama/config/models.ini` and `audiocpp/server.json` don't change when the folder does. Bind mounts resolve at container start — changing this needs no image rebuild, only `docker compose up -d llama audiocpp`. The audio.cpp TTS GGUFs and where to get them are listed in [../README.md](../README.md#audiocpp-tts).

**`qwen4-35b` can load from a Docker volume instead**, which is several times faster than a Windows folder. It is optional, and the volume's name is configurable, so you can use one you already have: see [../README.md](../README.md#load-qwen4-35b-from-a-docker-volume). By default its path, `/llm-models`, is this same folder.

The Whisper model stays in this folder regardless of `GGUF_MODELS_DIR`.

## Used by

**Services:** `llama` and `audiocpp` in [docker-compose.yml](../docker-compose.yml); `whisper` mounts only `ggml-base.en.bin` (below)  
**Mount:** `${GGUF_MODELS_DIR:-./models}:/models:ro` (read-only inside container); `llama` also mounts it at `/llm-models`, unless a Docker volume replaces that  
**Referenced via:** preset config in `llama/config/models.ini`, model entries in `audiocpp/server.json`

Switch model without restart via **autoload** — name the target model in an inference request and `--models-max 1` evicts the currently loaded model (the request blocks until the new model loads):

```bash
curl http://localhost:8080/v1/chat/completions \
  -d '{"model":"qwen-28b","messages":[{"role":"user","content":"hi"}],"max_tokens":1}'
```

`POST /v1/models` did **not** switch models on the old fork build (it 404ed) and is untested on upstream; the app uses autoload. Probe the loaded preset with `GET /v1/models` and read each item's `status.value` (`unloaded`/`loading`/`loaded`).

Or restart the service:

```bash
docker compose up -d llama
```

### Whisper.CPP

The hardened `whisper` service mounts only
`ggml-base.en.bin` at `/models/ggml-base.en.bin` (read-only). Provision it with
the warm-up service, which verifies it, rather than downloading it by hand. From `Infra/`:

```powershell
docker compose -f docker-compose.warmup.yml run --rm whisper
```

The companion `whisper-models.sha256` manifest pins the artifact's immutable
source revision, SHA-256 and byte length. Do not manually replace this file;
update and review the manifest first, then rerun the provisioner.

## Required files

Each preset in `llama/config/models.ini` points at a `.gguf` file expected in this folder. Download whichever preset(s) you intend to use; the app needs `qwen-28b` and `gemma-12b` (see [../README.md](../README.md#attribution-preset--qwen-28b)). Filenames must match the `model = /models/...` (or `/llm-models/...`) path in the preset exactly.

| Preset | Expected file |
| --- | --- |
| `qwen-28b` | `Qwen3.6-28B-REAP20-A3B-Q4_K_M.gguf` |
| `qwen4-35b` | `Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf` and `…-00002-of-00002.gguf` (both shards, side by side) |
| `qwen-9b` | `Qwen3.5-9B-UD-Q4_K_XL.gguf` |
| `qwen-4b` | `Qwen3.5-4B-UD-Q4_K_XL.gguf` |
| `gemma-12b` | `gemma-4-12B-it-qat-UD-Q4_K_XL.gguf` |
| `gemma-12b_QAT` | `gemma-4-12B-it-qat-UD-Q4_K_XL.gguf` |
| `gemma-4b` | `gemma-4-E4B-it-UD-Q4_K_XL.gguf` |
| `lamma-3.1-8b` | `Llama-3.1-8B-Instruct-Q6_K.gguf` |
| `lamma-3.2-3b` | `Llama-3.2-3B-Instruct-Q8_0.gguf` |

`qwen-28b` is a Mixture-of-Experts model (~3B active params per token), runnable on 8 GB VRAM with CPU offload of
expert layers (`n-cpu-moe`). The offloaded experts are mlocked in the WSL VM, which must be sized for them
(16 GB; see [../README.md](../README.md#host--wsl-memory)).

`qwen4-35b` is optional (see [../README.md](../README.md#qwen4-option--qwen4-35b)). Its files come from Unsloth's
`unsloth/Qwen4-35B-A3B-GGUF`, revision `252c8a4e6592fd0e6e9a603f0230eb55eddcbe5c`, folder `UD-Q4_K_XL/`. Put both
shards flat in this folder, or in the root of [your Docker volume](../README.md#load-qwen4-35b-from-a-docker-volume) (the preset names shard 1; llama loads shard 2 from beside it) and check them:

| File | Bytes | SHA-256 |
| --- | --- | --- |
| `Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf` | 24719106144 | `df7f699db92f4950ec820c89925eb40d912ea6a4c3f0388610b37ffe8a9421e6` |
| `Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf` | 11520258240 | `419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4` |

The vision projector (`mmproj-F16.gguf`) isn't needed.

A shared `GGUF_MODELS_DIR` may hold files other projects use (e.g. LocalLLM's `gemma-4-26B-A4B-it-UD-Q4_K_M.gguf`);
check before deleting a file no ReadToMe preset names.

Download GGUF quants from HuggingFace — search the model name and pick the matching quant (Q4_K_M / Q4_K_XL), then place it here:

```bash
pip install huggingface-hub
huggingface-cli download <repo-id> <filename.gguf> --local-dir ./Infra/models
```
