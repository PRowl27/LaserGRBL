# Build and development environment

## Status

The original instructions report macOS ARM64 and no .NET SDK installed. This has not been independently verified during documentation refactoring.

## Before installing or changing anything

Record:

``` bash
uname -m
sw_vers
git status --short
git branch --show-current
command -v dotnet
```

If `dotnet` is available:

``` bash
dotnet --list-sdks
dotnet --info
```

Do not assume the SDK is missing or install dependencies without checking first.

## Framework policy

The original instructions proposed `net8.0`. Treat that as a candidate, not an accepted target. Before choosing a framework, verify:

- Support lifecycle and current SDK availability.
- Existing source and package compatibility.
- macOS ARM64, Linux and Windows target support.
- CI and packaging requirements.

Do not upgrade the framework solely because it is newer. Document the selected version and rationale.

## Baseline build

Determine actual solution/project paths from the repository. Record exact commands, working directory, exit status and relevant errors. Do not invent a successful build.

## Future canonical commands

Populate after verification:

- Restore: TBD
- Build: TBD
- Unit tests: TBD
- Emulator integration tests: TBD
- Format/lint: TBD
- Package: TBD

## Native dependencies

The original instructions proposed libusb, Potrace and Autotrace alternatives. Verify whether they are required, which platforms need them, their package versions, installation steps and licensing before documenting them as mandatory.
