#!/usr/bin/env bash
# Records what the original LaserGRBL parser does with every fixture, for Core.Tests to compare the port with.
# Run it after adding or changing a fixture. Needs the .NET SDK and Mono.
#
# It builds the original in a temporary folder from the baseline commit, so LaserGRBL/ is neither used nor changed.
# It only reads files and prints text. It never opens a connection to a machine.
set -euo pipefail

baseline=1f9337b
here=$(cd "$(dirname "$0")" && pwd)
tests=$here/../Core.Tests
root=$(git -C "$here" rev-parse --show-toplevel)
mono_lib=${MONO_LIB:-$(brew --prefix mono)/lib/mono}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

git -C "$root" archive "$baseline" LaserGRBL | tar -x -C "$work"
dotnet build "$work/LaserGRBL/LaserGRBL.csproj" -nologo -v quiet -clp:ErrorsOnly -p:Configuration=Release \
  -p:FrameworkPathOverride="$mono_lib/4.0-api" \
  -p:CustomBeforeMicrosoftCommonTargets="$here/Oracle.targets" \
  -p:RunPostBuildEvent=Never

mkdir "$work/run" "$work/fixtures" "$work/home"
cp "$work/LaserGRBL/bin/Release/LaserGRBL.exe" "$work/run/"
cp "$tests"/Fixtures/*.nc "$root"/sample_gcode/*.nc "$work/fixtures/"
mcs -nologo -define:UPSTREAM -out:"$work/run/Oracle.exe" -r:"$work/run/LaserGRBL.exe" -r:System.Drawing.dll -r:WindowsBase.dll \
  "$here/Program.cs" "$tests/ParserReport.cs"

# The original writes its settings under the home folder, so give it a temporary one.
HOME=$work/home XDG_CONFIG_HOME=$work/home mono "$work/run/Oracle.exe" "$work/fixtures" "$tests/Fixtures"
echo "Recorded $(ls "$tests"/Fixtures/*.expected.txt | wc -l | tr -d ' ') files in Core.Tests/Fixtures"
