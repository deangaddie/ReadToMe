#!/usr/bin/env bash
# The whole benchmark, one GPU job at a time. Log: $BENCH_ROOT/queue.log
cd "$(dirname "$0")"; R=D:/Dev/Read/bench-640
go(){ echo "== $(date +%T) $*"; node run.mjs "$@" || echo "!! FAILED $*"; }
{
go --model gemma-12b --style Chapter
go --model qwen4-35b --style Chapter
go --model gemma-12b --style Full
go --model qwen4-35b --style Full
go --model gemma-12b --style Chapter
echo "== $(date +%T) QUEUE 1 DONE"
} >> $R/queue.log 2>&1
