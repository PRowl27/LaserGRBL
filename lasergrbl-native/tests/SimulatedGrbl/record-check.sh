#!/usr/bin/env bash
# Records which lines GRBL refuses, for Core.Tests to compare GrblCheck with. Run build.sh first.
# Reads check-cases.txt: one program per line, with | between its G-code lines. Lines that start with # are comments.
# Writes check-cases.expected.txt: the number of the first error, or 0, a tab, and the program.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
validate=$here/bin/gvalidate.exe
test -x "$validate" || { echo "Run build.sh first." >&2; exit 1; }
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

check() { # number, program
  mkdir "$work/$1"
  cd "$work/$1"
  printf '%s\n' "$2" | tr '|' '\n' > program.nc
  code=0
  perl -e 'alarm 2; exec @ARGV' "$validate" -s program.nc > /dev/null 2>&1 < /dev/null || code=$?
  if [ "$code" = 142 ]; then
    # It does not carry out moves, so it waits forever once an arc has filled its buffer, and on M0. GRBL has accepted these.
    # It never reads the lines after them, so they have to be on the last line.
    if tail -n 1 program.nc | grep -qE 'G0?[23]([^0-9]|$)|M0*([^0-9]|$)'; then code=0; else code=TIMEOUT; fi
  fi
  printf '%s\t%s\n' "$code" "$2" > result
}
export -f check
export work validate

grep -v -e '^#' -e '^$' "$here/check-cases.txt" > "$work/cases"
n=0
while IFS= read -r program; do
  n=$((n + 1))
  printf '%05d\0%s\0' "$n" "$program"
done < "$work/cases" | xargs -0 -n 2 -P 6 bash -c 'check "$1" "$2"' _ 2> /dev/null

{ echo "# Recorded from GRBL 1.1h by record-check.sh. Do not edit."; cat "$work"/[0-9]*/result; } > "$work/expected"
if grep TIMEOUT "$work/expected" >&2; then exit 1; fi
count=$(wc -l < "$work/cases" | tr -d ' ')
test "$(grep -vc '^#' "$work/expected")" = "$count" || { echo "Some programs gave no result." >&2; exit 1; }
cp "$work/expected" "$here/check-cases.expected.txt"
echo "Recorded $count programs"
