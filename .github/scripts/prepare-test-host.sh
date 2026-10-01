#!/usr/bin/env bash
# Prepares the runner for the integration tests while the solution restores and builds (CI starts it in the background):
# pulls the images ApiFixture starts (6.5 GB, otherwise pulled only when the fixture starts) and installs the system
# libraries of Playwright's Chromium. Writes the exit code to $1 when done, so a later step can wait for it.
set -uo pipefail

done_file="${1:?usage: prepare-test-host.sh <done-file>}"
root="$(cd "$(dirname "$0")/../.." && pwd)"

mapfile -t images < <(grep -oP '(?<=Builder\(")[^"]+' "$root/tests/LeaseCore.Api.IntegrationTests/ApiFixture.cs" | sort -u)
playwright="$(grep -oP '(?<=Include="Microsoft.Playwright" Version=")[^"]+' "$root/Directory.Packages.props")"

pids=()
for image in "${images[@]}"; do
  ( start=$SECONDS; docker pull --quiet "$image" > /dev/null && echo "pulled $image in $(( SECONDS - start ))s" ) &
  pids+=($!)
done

# The npm package of the same version lists the same system dependencies as the .NET one.
( start=$SECONDS; npx --yes "playwright@$playwright" install-deps chromium-headless-shell > /dev/null && echo "installed Playwright $playwright dependencies in $(( SECONDS - start ))s" ) &
pids+=($!)

rc=0
for pid in "${pids[@]}"; do
  wait "$pid" || rc=1
done

echo "$rc" > "$done_file"
exit "$rc"
