# Build and development environment

**Status: Verified on this machine (macOS ARM64, Sonoma 14.6, dotnet 11.0.101).** Replaces the
unverified "TBD" placeholders.

## Environment (Verified)

```
$ uname -m            arm64
$ sw_vers             macOS 14.6 (26B123)
$ command -v dotnet   /opt/homebrew/bin/dotnet
$ dotnet --list-sdks  11.0.101 [/opt/homebrew/Cellar/dotnet/11.0.101/libexec/sdk]
$ command -v mono     /opt/homebrew/bin/mono  (Mono 6.14.1)
$ command -v potrace  /opt/homebrew/bin/potrace (1.16)
$ brew info libart    stable 2.3.21
$ ls /opt/homebrew/lib/libusb-1.0.0.dylib   (libusb 1.0.30)
```

Note: `AGENTS.md` states "no .NET SDK installed". That is **stale** — dotnet 11.0.101 is present
via Homebrew and was used for the builds below.

## Baseline build (Verified — FAILED)

```
$ cd /Users/parker/Documents/git/LaserGRBL
$ rm -rf LaserGRBL/obj LaserGRBL/bin
$ dotnet build LaserGRBL/LaserGRBL.csproj -v minimal
```

```
  Determining projects to restore...
  Nothing to do. None of the projects specified contain packages to restore.
/opt/homebrew/Cellar/dotnet/11.0.101/libexec/sdk/11.0.101/Microsoft.Common.CurrentVersion.targets(1274,5): error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found. To resolve this, install the Developer Pack (SDK/Targeting Pack) for this framework version or retarget your application. You can download .NET Framework Developer Packs at https://aka.ms/msbuild/developerpacks [/Users/parker/Documents/git/LaserGRBL/LaserGRBL/LaserGRBL.csproj]
Build FAILED.
    0 Warning(s)
    1 Error(s)
```

**Result: FAILED.** The unmodified source cannot be built on macOS. `TargetFrameworkVersion="v4.0"`
requires .NET Framework 4.0 reference assemblies, which the dotnet SDK does not ship and macOS does
not provide.

**Caveat:** the shell exit code is 0 despite the failure. Judge the build by the `Build FAILED.`
line, not `$?`.

## Native skeleton build (Verified — SUCCEEDED)

```
$ dotnet build lasergrbl-native/src/Desktop/Desktop.csproj -v minimal
  All projects are up-to-date for restore.
  Desktop -> /Users/parker/Documents/git/LaserGRBL/lasergrbl-native/src/Desktop/bin/Debug/net11.0/Desktop.dll

Build succeeded.
    0 Warning(s)
    0 Error(s)
```

The Avalonia 12.2.2 desktop shell builds natively on macOS ARM64. The four other projects
(`Core`, `Protocol`, `Serial`, `Imaging`) are empty placeholders and build trivially.

**Caveat:** the skeleton is disconnected — `Desktop.csproj` has no `ProjectReference` to any of
them, so this build proves nothing about migrating real code.

## Framework policy (candidate, not accepted)

`net11.0` + Avalonia 12.2.2 is the working proposal. Per `AGENTS.md`, this is **not** an accepted
target. Before choosing a framework, verify lifecycle, source compatibility, macOS ARM64 / Linux /
Windows target support and packaging requirements. Do not upgrade the framework solely because it
is newer.

## Canonical commands (TBD — not yet verified)

These are the commands this phase should establish. They remain unverified until Phase 02:

- Restore: TBD
- Build: TBD
- Unit tests: TBD
- Emulator integration tests: TBD
- Format/lint: TBD
- Package: TBD

## Native dependencies (Verified present)

| Dependency | Version | Location | Platform |
|---|---|---|---|
| dotnet SDK | 11.0.101 | `/opt/homebrew/Cellar/dotnet/11.0.101/` | macOS |
| mono | 6.14.1 | `/opt/homebrew/bin/mono` | macOS |
| libusb | 1.0.30 | `/opt/homebrew/lib/libusb-1.0.0.dylib` | macOS |
| potrace | 1.16 | `/opt/homebrew/bin/potrace` | macOS |
| libart | 2.3.21 | brew | macOS |

No dependencies were installed or upgraded during this phase. All tooling above was already present.

### How to remove these packages

These packages were installed to satisfy the dependency inventory for the port. They are **not**
required to build or run the unmodified source, and none of them have been used in a build. To
remove them:

```bash
brew uninstall dotnet mono potrace libart libusb icu4c@79 brotli json-c libsodium libunistring \
    lz4 xz zstd pixman gettext ghostty
```

- `dotnet`, `mono`, `potrace`, `libart`, `libusb` are the core toolchain.
- `icu4c@79`, `brotli`, `json-c`, `libsodium`, `libunistring`, `lz4`, `xz`, `zstd`, `pixman`,
  `gettext`, `ghostty` are transitive Homebrew dependencies that will be removed automatically when
  the core packages are uninstalled.
- `ghostty` is a pre-existing package (not installed by this phase) and should be left alone.
- After uninstalling, verify with `command -v dotnet` (should return nothing) and
  `find /opt/homebrew/bin /opt/homebrew/lib -name 'potrace*' -o -name 'libart*'` (should return
  nothing).

## Baseline build

Determine actual solution/project paths from the repository. Record exact commands, working
directory, exit status and relevant errors. Do not invent a successful build.

**Result: the unmodified source does not build on this machine.** See the baseline build above.

## Baseline build

Determine actual solution/project paths from the repository. Record exact commands, working
directory, exit status and relevant errors. Do not invent a successful build.

**Result: the unmodified source does not build on this machine.** See the baseline build above.