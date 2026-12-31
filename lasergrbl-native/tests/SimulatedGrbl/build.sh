#!/usr/bin/env bash
# Builds GRBL's own 1.1h firmware as a normal program, for tests without hardware. It connects to nothing.
# Needs Git, make and a C compiler. The result is in bin/, which Git ignores. Both projects are GPLv3 and are not shipped.
set -euo pipefail

firmware=https://github.com/gnea/grbl
firmware_commit=bfb67f0c7963fe3ce4aaf8a97f9009ea5a8db36e
simulator=https://github.com/grbl/grbl-sim
simulator_commit=9bdd1654c7eb6cacf03e35340b38c962bcebe013

here=$(cd "$(dirname "$0")" && pwd)
patch=$(git -C "$here" rev-parse --show-toplevel)/docs/planning/phases/attachments/grbl-sim-fixes.patch
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

fetch() { # url, commit, folder
  git init -q "$3"
  git -C "$3" fetch -q --depth 1 "$1" "$2"
  git -C "$3" checkout -q FETCH_HEAD
}
fetch "$firmware" "$firmware_commit" "$work/grbl"
fetch "$simulator" "$simulator_commit" "$work/grbl/grbl/grbl-sim"

source=$work/grbl/grbl/grbl-sim
git -C "$source" apply "$patch"

# The old code gives hundreds of harmless warnings. clang and gcc have different options to hide them.
if cc --version | grep -qi clang; then quiet=-Wno-everything; else quiet=-w; fi
if ! make -C "$source" PLATFORM=LINUX LINUX_LIBRARIES=-pthread FLAGS="-g -O2 -fcommon $quiet" new > "$work/make.log" 2>&1; then
  tail -30 "$work/make.log" >&2
  exit 1
fi

# Delete before copying: macOS refuses to start a program that was overwritten in place.
mkdir -p "$here/bin"
rm -f "$here/bin/grbl_sim.exe" "$here/bin/gvalidate.exe"
cp "$source/grbl_sim.exe" "$source/gvalidate.exe" "$here/bin/"

mkdir "$work/run" && cd "$work/run"
answers() { # text; waits up to 20 s for it, because macOS is slow to start a new program for the first time
  for _ in $(seq 100); do grep -a -q -F "$1" answer 2>/dev/null && return; sleep 0.2; done
}
# Byte 6 ends the simulator.
{ answers "Grbl 1.1h"; printf '$I\n'; answers "[OPT:"; printf '\006'; } | "$here/bin/grbl_sim.exe" -n > answer 2>/dev/null
version=$(tr -d '\r' < answer | grep -a -o '\[VER:[^]]*\]' || true)
echo "${version:-The simulator did not answer.}"
test "$version" = '[VER:1.1h.20190830:]'
