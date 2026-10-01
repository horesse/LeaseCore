#!/usr/bin/env bash
# Appends a CTRF report (xunit -ctrf) to the job summary (totals, failed tests, the slowest tests) and annotates the failed tests.
# Usage: test-summary.sh <title> <ctrf.json>...
set -euo pipefail

title="$1"
shift
out="${GITHUB_STEP_SUMMARY:-/dev/stdout}"

for report in "$@"; do
  if [[ ! -f "$report" ]]; then
    echo "### $title: no report (the run did not finish)" >> "$out"
    continue
  fi

  jq -r --arg title "$title" '
    .results as $r
    | ($r.summary) as $s
    | "### \(if $s.failed > 0 then "❌" else "✅" end) \($title): \($s.passed) passed, \($s.failed) failed, \($s.skipped) skipped in \((($s.stop - $s.start) / 1000) | floor) s",
      "",
      ( [$r.tests[] | select(.status == "failed")] as $failed
        | if ($failed | length) > 0 then
            "**Failed**", "", ($failed[] | "- `\(.name)`"), ""
          else empty end ),
      "<details><summary>Slowest tests</summary>",
      "",
      "| s | test |",
      "|--:|------|",
      ([$r.tests[]] | sort_by(-.duration) | .[:10][] | "| \((.duration / 100 | floor) / 10) | \(.name) |"),
      "",
      "</details>",
      ""
  ' "$report" >> "$out"

  # Annotations on the run page for the failed tests.
  jq -r '.results.tests[] | select(.status == "failed") | "::error title=\(.name)::\((.message // "failed") | gsub("\n"; " ") | .[:500])"' "$report"
done
