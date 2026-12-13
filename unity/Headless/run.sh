#!/bin/bash
# run.sh <chapters> <modes> <seeds> -> one line per battle, 4 processes in parallel
cd "$(dirname "$0")"
jobs=(); for c in $1; do for m in $(echo $2 | grep -o .); do for s in $(seq 1 $3); do jobs+=("$c $m $s $s"); done; done; done
printf '%s\n' "${jobs[@]}" | xargs -P 4 -L 1 sh -c 'dotnet bin/Release/net8.0/Headless.dll $0 $1 $2 $3' | sort
