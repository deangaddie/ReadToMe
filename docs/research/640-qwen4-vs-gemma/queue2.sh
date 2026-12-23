#!/usr/bin/env bash
# Second queue: complete cast, start-up times, repeats, qwen-28b reference. Starts when queue 1 is done.
cd "$(dirname "$0")"; R=D:/Dev/Read/bench-640
go(){ echo "== $(date +%T) $*"; node run.mjs "$@" || echo "!! FAILED $*"; }
until grep -q "QUEUE 1 DONE" $R/queue.log; do sleep 5; done
{
go --model qwen4-35b --style Chapter --frozen frozen-full --tag fullcast
go --model gemma-12b --style Chapter --frozen frozen-full --tag fullcast
for m in gemma-12b qwen4-35b; do for i in 1 2; do
  go --model $m --only pride-and-prejudice:1 --cold-app --drop-caches --tag coldstart
done; go --model $m --only pride-and-prejudice:1 --cold-app --tag coldstart-cached; done
go --model qwen4-35b --style Full
go --model qwen4-35b --style Chapter
go --model gemma-12b --style Full
[ "$(date +%H%M)" -lt 0400 ] && go --model qwen-28b --style Full
echo "== $(date +%T) QUEUE 2 DONE"
} >> $R/queue.log 2>&1
