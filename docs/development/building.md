# Build and development environment

**Status:** verified 2026-12-31 and 2027-01-01 on macOS 27.2 (26B123), Apple Silicon, .NET SDK 11.0.101. Every command
below was run on that machine. The tests also passed on Linux and Windows,
on GitHub.

## Environment

| Tool | Version | Needed for |
|---|---|---|
| .NET SDK (Homebrew) | 11.0.101, runtime 11.0.1 | Building and testing the port |
| Mono (Homebrew) | 6.14.1 | Only for recording the original's results, see below |

`libusb` 1.0.30, `potrace` 1.16 and `libart` 2.3.21 are also installed through Homebrew. Nothing in the
source uses them (see `docs/planning/PORTING_AUDIT.md` §3), and no other installed package depends on
them.

## Canonical commands

Run from the repository root.

```bash
# Build everything in the port
dotnet build lasergrbl-native/lasergrbl-native.slnx

# Run all tests
dotnet test lasergrbl-native/lasergrbl-native.slnx

# List tests without running them
dotnet test lasergrbl-native/tests/Core.Tests/Core.Tests.csproj --list-tests

# Start the application, with an optional file
dotnet run --project lasergrbl-native/src/Desktop -- sample_gcode/sailfish_point.nc

# Show SDK and runtime information
dotnet --info
```

Last result: build succeeded for all eight projects with 0 warnings and 0 errors; 637 tests passed, 0 failed (2027-01-01). Eight of them need the
[simulated GRBL](#simulated-grbl) and are skipped if it was not built.

`.github/workflows/tests.yml` runs the same build and tests on macOS, Linux and Windows after a push to `port-to-native` and for pull
requests. There, warnings are errors. On macOS and Linux it also builds the simulated GRBL first; this step has not run yet.

**Exit codes are reliable.** `dotnet build` returns 1 when a build fails. Piping it (for example into
`tail`) returns the exit code of the last command in the pipe instead, so run `set -o pipefail` first or do
not pipe.

New projects must be added to the solution, otherwise the commands above skip them silently:

```bash
dotnet sln lasergrbl-native/lasergrbl-native.slnx add --in-root <path to .csproj>
```

## Upstream baseline build

### As published: fails

```
$ dotnet build LaserGRBL/LaserGRBL.csproj -v minimal
... error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found. ...
Build FAILED.
```

The .NET SDK does not ship .NET Framework 4.0 reference assemblies.

### With Mono's reference assemblies: compiles

All 751 upstream C# files compile unmodified when the build uses the reference assemblies that ship with Mono. This
gives us the original parser to compare the port with.

## Comparing the port with the original

The tests compare the port with recorded results of the original, so running them needs only the .NET SDK. Record again
after adding or changing a fixture, which needs Mono too:

```bash
lasergrbl-native/tests/UpstreamOracle/record.sh
```

The script builds the original in a temporary folder from the baseline commit, runs it on every fixture and writes the
`*.expected.txt` files in `lasergrbl-native/tests/Core.Tests/Fixtures/`. It does not use or change `LaserGRBL/`, and it
never opens a connection to a machine. It finds Mono through Homebrew. Elsewhere, set `MONO_LIB` to Mono's `lib/mono`
folder.

Two files adapt the build to Mono:

- `Shim.cs`: `PreviewForm.cs` has an unused `using System.Diagnostics.Eventing.Reader;` and Mono does not provide that
  namespace.
- `Oracle.targets`: form resources contain images that need `libgdiplus` to process, which is not installed. The CSV
  resources are kept.

**The result is a library to test against, not a working application.** Its windows cannot open because their resources
are missing. When calling it from other code under Mono:

- Redirect `HOME` and `XDG_CONFIG_HOME` to a temporary directory. `Settings` creates a `LaserGRBL` folder in the user's
  configuration directory.
- `GrblFile.LoadFile` does not work outside Windows, because it times itself with `Tools.HiResTimer`, which calls
  `Kernel32.dll`. Fill `GrblFile.Commands` directly and invoke the private `Analyze()` by reflection.
- `GrblCore.Configuration` ignores an empty configuration and keeps the previous one. Always set the values you need.
- Do not open a COM wrapper from it.

## Simulated GRBL

GRBL's own 1.1h firmware can run as a normal program, `grbl_sim.exe`. It connects to nothing. Building it needs Git, make, a C compiler and a
network connection. `Core.Tests` does not need it, because its answers are recorded. Eight tests in `Protocol.Tests` talk to it, and are skipped
without it.

```bash
# Build it into lasergrbl-native/tests/SimulatedGrbl/bin/, which Git ignores
lasergrbl-native/tests/SimulatedGrbl/build.sh

# Record GRBL's answers again after changing check-cases.txt
lasergrbl-native/tests/SimulatedGrbl/record-check.sh
```

| Program | Purpose |
|---|---|
| `grbl_sim.exe` | The controller, on standard input and output. Byte 6 ends it. |
| `gvalidate.exe` | Checks a file. Its exit code is GRBL's first error number, or 0. It never ends after a valid arc or `M0`. |

Both are normal macOS programs (arm64) despite their names.

### Source and license

| Part | Source | Commit | License |
|---|---|---|---|
| Firmware | <https://github.com/gnea/grbl> | `bfb67f0c7963fe3ce4aaf8a97f9009ea5a8db36e`; reports `[VER:1.1h.20190830:]` | GPL version 3 or later |
| Simulator | <https://github.com/grbl/grbl-sim>. It calls itself experimental and has no version numbers. | `9bdd1654c7eb6cacf03e35340b38c962bcebe013` | GPL version 3 or later (source files; `LICENSE.md` has the text of version 3) |
| Our changes | `docs/planning/phases/attachments/grbl-sim-fixes.patch` | In this repository | Same as the simulator |

On 2027-01-01 both commits were still the newest of their repositories. We always build it from
source and use no finished program from elsewhere. It is not part of our packages. If that changes, the GPL requires its source to be offered too.

**What `build.sh` does:** fetches both commits, puts the simulator into the firmware's `grbl/grbl-sim/` folder, applies the patch, and runs
`make PLATFORM=LINUX LINUX_LIBRARIES=-pthread FLAGS="-g -O2 -fcommon …" new`. Then it starts the program and compares its version. `PLATFORM=LINUX` is
right for macOS too: it selects the simulator's POSIX source file. The library `rt` is left out because macOS does not have it.

### Platforms

| Platform | State | Evidence |
|---|---|---|
| macOS 27.2, Apple Silicon, Apple clang 21 | **Verified** | Built and run again on 2027-01-01 from the pinned commits |
| Linux | **Not verified. Open blocker** for protocol tests there, see `docs/planning/RISKS.md` | The simulator's README lists Linux as supported. All quoted `#include` names match the files exactly, also in upper and lower case (checked). Never compiled with gcc or started. |
| macOS on GitHub | Not verified | The workflow builds it since 2027-01-01, but has not run with this change yet |
| Windows | Not verified | The README lists it, but `build.sh` needs bash and our patch was only used with the POSIX file |

## Framework policy

`net11.0` is the accepted target framework. Avalonia 12.2.2 is the accepted user interface library (R1 in
`docs/planning/ROADMAP.md`). The evidence is in
`docs/architecture/overview.md`.
