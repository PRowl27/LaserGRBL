# Migration log

**Status: Phase 01 — feasibility complete. Phase 02 — not started.**

## Current status

Phase 01 (feasibility and repository audit) is complete. Findings are recorded in
[`PORTING_AUDIT.md`](PORTING_AUDIT.md) with evidence. Blockers are recorded in
[`RISKS.md`](RISKS.md).

No migration code has been written. No wholesale rewrite has begun. No dependencies have been
installed or upgraded. No hardware has been connected. No commands have been sent to a physical
GRBL controller.

## Handoff

- **Current phase:** Phase 01 — feasibility (complete).
- **Next action:** Phase 02A — establish the smallest reliable portable build and testing
  foundation (see `docs/planning/ROADMAP.md`).
- **Blockers:** `.NET Framework 4.0` cannot build on macOS (missing reference assemblies);
  WinForms has no macOS/Linux implementation; Win32 P/Invoke and registry access must be split by
  platform. All are confirmed, not assumed.
- **Do not start migration before the feasibility audit is reviewed.**

## Entry template

### Date / revision

- Phase: 01 — Feasibility (complete).
- Branch: `port-to-native`.
- Objective: Verify source, dependencies, build requirements, emulator and migration strategy.
- Files changed: `docs/planning/PORTING_AUDIT.md`, `docs/architecture/overview.md`,
  `docs/development/building.md`, `docs/planning/MIGRATION.md`, `docs/planning/RISKS.md`,
  `docs/planning/ROADMAP.md`.
- Commands and results: see `docs/development/building.md`.
- Tests: see `docs/testing/strategy.md` — none run (hardware not authorized; emulator has no test
  hook).
- Decisions: none accepted. `net11.0` + Avalonia 12.2.2 is a working proposal only.
- Blockers: `.NET Framework 4.0` build failure; WinForms; Win32 P/Invoke; registry access.
- Next action: Phase 02A backend migration.

## Verification summary

| Check | Result |
|---|---|
| Repository state | `port-to-native`, HEAD `82efe07`, 751 `.cs` files in `LaserGRBL/`. |
| Upstream reference | **Tracked** — `origin` = fork, `upstream` = arkypita/LaserGRBL. No submodule. |
| Baseline build | **FAILED** — `.NET Framework 4.0` reference assemblies not found. |
| Native skeleton build | **SUCCEEDED** — `Desktop.csproj` builds (Avalonia 12.2.2 on macOS ARM64). |
| Emulator | **Verified present** — `Grblv11Emulator` implements the full GRBL v1.1 protocol. |
| Test project | **Placeholder** — `netcoreapp3.1` + `UseWindowsForms=true`, not referenced from `.sln`. |
| Hardware | **Not connected.** No commands sent to physical GRBL. |

## Entry template (continued)

### Date / revision

- Phase: 02A — Foundation.
- Branch: `port-to-native`.
- Objective: Establish a portable Core project targeting the selected supported framework, create
  the smallest useful test project referencing Core, establish a reproducible build and test
  command, add one minimal infrastructure test, confirm the project builds and the test executes
  on macOS ARM64.
- Files changed: to be recorded at commit time.
- Commands and results: to be recorded at commit time.
- Tests: to be recorded at commit time.
- Decisions: to be recorded at commit time.
- Blockers: to be recorded at commit time.
- Next action: to be recorded at commit time.