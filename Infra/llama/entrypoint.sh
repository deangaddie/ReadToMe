#!/bin/bash
set -euo pipefail

MODELS_FILE="${LLAMA_MODELS_FILE:-/config/models.ini}"
HOST="${LLAMA_HOST:-0.0.0.0}"
PORT="${LLAMA_PORT:-8080}"

BASE_ARGS=(
  "--host" "$HOST"
  "--port" "$PORT"
  "--models-preset" "$MODELS_FILE"
  "--models-max" "1"
  # Never fetch: every preset names a local GGUF (/models or /llm-models). Holds in router mode with autoload.
  "--offline"
)

exec /usr/local/bin/llama-server "${BASE_ARGS[@]}"
