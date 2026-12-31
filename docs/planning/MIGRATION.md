# Migration log

**Status:** Phases 01 and 02A complete. Phase 02B ready to start, not started.

## Handoff

- **Next action:** Phase 02B — G-code parsing and regression tests, when the project owner asks for it. The plan is
  in `docs/planning/phases/02b-gcode-parsing.md`, and its decisions have been made.
- **Blockers for 02B:** none. Risks for later phases are in `docs/planning/RISKS.md`.
- No upstream code has been migrated. No hardware has been connected, and no commands have been sent to a physical
  GRBL controller.

## Verification summary

Checked 2026-12-30 on macOS 27.2, Apple Silicon. Commands are in `docs/development/building.md`.

| Check | Result |
|---|---|
| Upstream source | `LaserGRBL/`, `LaserGRBL.Tests/` and `LaserGRBL.sln` are identical to `upstream/master` (`1f9337b`) |
| Solution build | **Passed**: six projects, 0 warnings, 0 errors |
| Tests | **1 passed**, 0 failed |
| Upstream build, as published | **Failed**: MSB3644, no .NET Framework 4.0 reference assemblies |
| Upstream build, with Mono's reference assemblies | **Passed**. Gives a library to compare against, not a working application. |
| Desktop application launch | Not tested |
| Emulator | Not run. It depends on Windows APIs. |
| Linux and Windows | Not tested |
| Hardware | Not connected |

## Log

Newest first. Each entry gives the objective, files changed, results and decisions.

### 2026-12-30 — Review after Phase 02A

- **Objective:** check the work so far, fix clear errors and prepare Phase 02B. No migration code was written.
- **Code fixes:**
  - `lasergrbl-native.slnx` was empty, so building the solution succeeded without building anything. It now lists
    all six projects.
  - The 02A test compared the text `net11.0` with a hard-coded copy, so it checked nothing about the build. It now
    checks the framework that `Core` was compiled for.
- **Document fixes:** `PORTING_AUDIT.md`, `RISKS.md`, `building.md` and `overview.md` were checked against the
  source and rewritten. The audit marks each correction. The most important ones:
  - Feed hold is byte `0x21`, not `0x1F`.
  - Neither USB serial implementation in the repository works on macOS as it stands. `libusb` is not involved.
  - Three NuGet packages proposed as alternatives do not exist.
  - The original stores settings and projects with `BinaryFormatter`, which was removed from .NET.
  - The emulator covers part of GRBL 1.1, not all of it, and does not run outside Windows.
  - The original does compile on macOS, so Phase 02B can compare against it.
- **Other document changes:** `ROADMAP.md` has current statuses, and its detail sections now use the same phase
  numbers as its table. The platform matrix in `docs/testing/strategy.md` shows actual results.
- **Added:** `docs/planning/phases/02b-gcode-parsing.md`, including ten parsing defects found by running the
  original, and `sample_gcode/sailfish_point.nc`, a raster job supplied by the project owner.
- **Decisions accepted by the project owner:**
  - `net11.0` is the target framework.
  - `docs/architecture/decisions/0001-incremental-port.md` is accepted.
  - Phase 02B ports the original's parsing defects unchanged, each with a test, and fixes only D4. The others must be
    decided before Phase 05.
  - Job time estimates may differ from the original's, because .NET 11 is more exact.
- **Next action:** Phase 02B.

### 2026-12-27 — Phase 02A: Foundation (complete)

- **Objective:** a portable `Core` project with a test project that references it, and repeatable build and test
  commands on macOS ARM64.
- **Files added:** `lasergrbl-native/src/Core/Foundation.cs`, and `Core.Tests.csproj` and `FoundationTests.cs` in
  `lasergrbl-native/tests/Core.Tests/`.
- **Dependencies added (tests only):** `Microsoft.NET.Test.Sdk` 17.11.1, `xunit` 2.9.2,
  `xunit.runner.visualstudio` 2.8.2, `coverlet.collector` 6.0.2.
- **Results:** `Core` builds; 1 infrastructure test passed (`CoreProjectIsBuildableAndReferenced`).
- **Decisions:** none accepted at that point. `net11.0` with Avalonia 12.2.2 was the working proposal.

### 2026-12-27 — Phase 01: Feasibility (complete)

- **Objective:** verify the source, dependencies, build requirements, emulator and migration strategy.
- **Results:** `docs/planning/PORTING_AUDIT.md` and `docs/planning/RISKS.md`.
- **Decisions:** none accepted.
