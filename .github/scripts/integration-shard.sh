#!/usr/bin/env bash
# Runs one shard of the integration tests: every test class whose position in the list is shard-1 modulo the shard count.
# Playwright scenarios (namespace .E2E) go first in the list, so the heavy browser classes spread evenly across the shards.
# Each shard starts its own containers and API, so a class never depends on another shard.
# Usage: integration-shard.sh <shard 1..N> <shard count> <results directory>
set -euo pipefail

shard="$1"
count="$2"
results="$3"
bin="tests/LeaseCore.Api.IntegrationTests/bin/Release/net10.0"
exe="$bin/LeaseCore.Api.IntegrationTests"

mapfile -t classes < <("$exe" -list classes | grep '^LeaseCore\.' | awk '{ print (/\.E2E\./ ? 0 : 1) "\t" $0 }' | sort | cut -f2)

args=()
for i in "${!classes[@]}"; do
  if (( i % count == shard - 1 )); then
    args+=(-class "${classes[$i]}")
  fi
done

echo "Shard $shard/$count: $(( ${#args[@]} / 2 )) of ${#classes[@]} classes"
printf '  %s\n' "${args[@]}" | grep -v '^  -class$'

mkdir -p "$results"
"$exe" "${args[@]}" -ctrf "$results/ctrf.json" -trx "$results/results.trx"
