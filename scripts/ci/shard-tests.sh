#!/usr/bin/env bash
# Prints the xUnit `-class <name>` filters for one shard of the test classes, on one line.
# Usage: shard-tests.sh <test-runner command> <shard-index 1..N> <shard-total>
# Classes are assigned largest-first to the lightest shard (weighted by test-method
# count), so every shard computes the identical split from the same build.
set -euo pipefail

runner="$1"; index="$2"; total="$3"

$runner -list methods 2>/dev/null \
  | grep -E '^[A-Za-z_][A-Za-z0-9_.+]*\.[A-Za-z0-9_]+$' \
  | awk '{ n = split($0, p, "."); c = p[1]; for (i = 2; i < n; i++) c = c "." p[i]; print c }' \
  | sort | uniq -c | awk '{ print $1 "\t" $2 }' | sort -t"$(printf '\t')" -k1,1nr -k2,2 \
  | awk -F'\t' -v idx="$index" -v total="$total" '
      BEGIN { for (s = 1; s <= total; s++) load[s] = 0 }
      {
        best = 1
        for (s = 2; s <= total; s++) if (load[s] < load[best]) best = s
        load[best] += $1
        if (best == idx) { printf "-class %s ", $2; picked++ }
      }
      END { print ""; if (!picked) { print "shard " idx " got no classes" > "/dev/stderr"; exit 1 } }'
