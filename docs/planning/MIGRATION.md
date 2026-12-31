# Migration log

**Status: Phase 01 — feasibility complete. Phase 02 — not started.**

## Current status

**Phase 01 — feasibility: complete.** Findings are recorded in `docs/planning/PORTING_AUDIT.md` with
evidence. Blockers are recorded in `docs/planning/RISKS.md`.

**Phase 02A — Foundation: complete.** The portable build and test foundation is established. The
`Core` project builds and the test executes natively on macOS ARM64. Findings are recorded in
`docs/development/building.md`.

**Phase 02B — G-code parsing: not started.**

No migration code has been written. No wholesale rewrite has begun. No dependencies have been
installed or upgraded. No hardware has been connected. No commands have been sent to a physical
GRBL controller.

## Handoff

- **Current phase:** Phase 02A — Foundation (complete).
- **Next action:** Phase 02B — G-code parsing and regression tests.
- **Blockers:** `.NET Framework 4.0` cannot build on macOS (missing reference assemblies);
  WinForms has no macOS/Linux implementation; Win32 P/Invoke and registry access must be split by
  platform. All are confirmed, not assumed.
- **Do not start migration before the feasibility audit is reviewed.**

## Entry template

### Date / revision

- Phase: 02A — Foundation (complete).
- Branch: `port-to-native`.
- Objective: Establish a portable Core project targeting the selected supported framework, create
  the smallest useful test project referencing Core, establish a reproducible build and test
  command, add one minimal infrastructure test, confirm the project builds and the test executes
  on macOS ARM64.
- Files changed: `lasergrbl-native/src/Core/Foundation.cs`,
  `lasergrbl-native/tests/Core.Tests/Core.Tests.csproj`,
  `lasergrbl-native/tests/Core.Tests/FoundationTests.cs`.
- Commands and results: see `docs/development/building.md`.
- Tests: 1 infrastructure test passed (`CoreProjectIsBuildableAndReferenced`).
- Decisions: `net11.0` + Avalonia 12.2.2 is the working proposal. No framework was accepted.
- Blockers: `.NET Framework 4.0` build failure; WinForms; Win32 P/Invoke; registry access.
- Next action: Phase 02B — G-code parsing and regression tests.

## Verification summary

| Check | Result |
|---|---|
| Repository state | `port-to-native`, HEAD `46eca0b`, 751 `.cs` files in `LaserGRBL/` + 3 in `lasergrbl-native/`. |
| Upstream reference | **Tracked** — `origin` = fork, `upstream` = arkypita/LaserGRBL. No submodule. |
| Baseline build | **FAILED** — `.NET Framework 4.0` reference assemblies not found. |
| Native skeleton build | **SUCCEEDED** — `Desktop.csproj` builds (Avalonia 12.2.2 on macOS ARM64). |
| Portable Core build | **SUCCEEDED** — `Core.csproj` builds (net11.0). |
| Test execution | **PASSED** — 1 test, 0 failed, on macOS ARM64 (net11.0). |
| Emulator | **Verified present** — `Grblv11Emulator` implements the full GRBL v1.1 protocol. |
| Test project | **Placeholder** — `netcoreapp3.1` + `UseWindowsForms=true`, not referenced from `.sln`. |
| Hardware | **Not connected.** No commands sent to physical GRBL. |

## Entry template (continued)

### Date / revision

- Phase: 02A — Foundation (complete).
- Branch: `port-to-native`.
- Objective: Establish a portable Core project targeting the selected supported framework, create
  the smallest useful test project referencing Core, establish a reproducible build and test
  command, add one minimal infrastructure test, confirm the project builds and the test executes
  on macOS ARM64.
- Files changed: `lasergrbl-native/src/Core/Foundation.cs`,
  `lasergrbl-native/tests/Core.Tests/Core.Tests.csproj`,
  `lasergrbl-native/tests/Core.Tests/FoundationTests.cs`.
- Commands and results: see `docs/development/building.md`.
- Tests: 1 infrastructure test passed (`CoreProjectIsBuildableAndReferenced`).
- Decisions: `net11.0` + Avalonia 12.2.2 is the working proposal. No framework was accepted.
- Blockers: `.NET Framework 4.0` build failure; WinForms; Win32 P/Invoke; registry access.
- Next action: Phase 02B — G-code parsing and regression tests.