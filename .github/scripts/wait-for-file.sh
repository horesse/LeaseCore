#!/usr/bin/env bash
# Waits for a background job started by an earlier step to write its exit code to $1, prints its log ($2) and exits with that code.
set -euo pipefail

done_file="$1"
log_file="$2"
timeout="${3:-600}"

for ((i = 0; i < timeout; i++)); do
  [[ -f "$done_file" ]] && break
  sleep 1
done

cat "$log_file" || true
if [[ ! -f "$done_file" ]]; then
  echo "::error::Background job did not finish in ${timeout}s"
  exit 1
fi

echo "Waited ${i}s"
exit "$(cat "$done_file")"
