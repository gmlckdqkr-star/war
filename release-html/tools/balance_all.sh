#!/bin/sh
# runs every map in parallel; results in $1 (default /tmp/bal)
D=${1:-/tmp/bal}; S=${2:-6}; P=${3:-none,turtle,good}; M=${4:-}
mkdir -p $D
for m in 0 1 2 3 4 5 6 7; do node tools/balance.mjs $S $P $m $M > $D/map$m.txt 2>&1 & done
wait
cat $D/map*.txt | grep -v '^#'
