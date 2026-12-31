# Cross-platform port roadmap

**Objective:** Port LaserGRBL to native macOS Apple Silicon and Linux, while preserving Windows support where feasible. Build a maintainable fork, preserve upstream behavior and existing G-code compatibility, and minimize unnecessary divergence.

## Initial success criteria (v0.1)

1.  Launch natively on macOS and Linux.
2.  Detect a supported Genmitsu / GRBL v1.1 controller.
3.  Connect to GRBL.
4.  Load an existing `.nc` file.
5.  Display its toolpath.
6.  Execute it with verified pause and stop functionality under human-controlled hardware validation.

## Non-goals for initial release

- Firmware changes.
- Non-GRBL controller support unless separately approved.
- Cloud or mobile control.
- Unnecessary feature redesign.
- Physical hardware automation.
- Complete feature parity before the minimum usable application works.

## Proposed phases

| Phase | Scope | Status |
|---|---|---|
| 01 — Feasibility | Repository and dependency audit | **Complete** — see `docs/planning/PORTING_AUDIT.md` |
| 01B — Upstream, framework and architecture decisions | Confirm upstream baseline, select target framework, accept architecture | **Complete** — upstream baseline `1f9337b`, target framework `net11.0`, and `docs/architecture/decisions/0001-incremental-port.md` accepted 2026-12-30 |
| 02A — Portable build and test foundation | New projects build and tests execute on macOS ARM64 | **Complete** — see `docs/planning/MIGRATION.md` |
| 02B — G-code parsing and regression tests | Existing `.nc` files parse with regression tests | **Complete** — see `docs/planning/phases/02b-gcode-parsing.md` |
| 02C — GRBL response parsing | Protocol fixtures pass without hardware | **Pending** |
| 02D — Protocol state and emulator integration | Controller state and modal information | **Pending** |
| 03 — Native desktop shell | Application launches natively on the primary target | **Pending** |
| 04 — Serial integration and simulated connection | Simulated transport, controller connection and status | **Pending** |
| 05 — Minimum usable application | Existing G-code, preview, streaming, pause, stop, origin and jogging | **Pending** |
| 06 — Daily-driver functionality | Raster, SVG, power/speed controls, settings and custom buttons | **Pending** |
| 07 — Packaging, parity and validation | Platform matrix, packaging and human-supervised hardware validation | **Pending** |

This ordering is a proposed decomposition of the original four-phase plan, not a commitment to rewrite or an estimate of elapsed time.

## Phase 01 — Feasibility (complete)

Findings are recorded in `docs/planning/PORTING_AUDIT.md` with evidence. Blockers are recorded in
`docs/planning/RISKS.md`.

**What Phase 01 established:**

- Upstream reference: `origin` = fork, `upstream` = arkypita/LaserGRBL. No submodule. `LaserGRBL/` is identical to
  the baseline.
- Baseline build: fails on macOS as published, because the .NET Framework 4.0 reference assemblies are missing. The
  source compiles with Mono's reference assemblies.
- Native skeleton: `lasergrbl-native/` builds (Avalonia 12.2.2 on macOS ARM64). At that point it contained no upstream
  code.
- Emulator: `Grblv11Emulator` covers part of GRBL 1.1. It has a usable interface for tests but runs only on Windows.
- Upstream test project: Windows only, with 4 test methods; not referenced from `LaserGRBL.sln`.
- Hardware: **not connected**; no commands sent to physical GRBL.

**Still open:** UI framework, serial library, settings format and imaging. They are listed in
`docs/planning/PORTING_AUDIT.md` §14.

## Phase 02 — Backend migration

Phase 02 is deliberately split into smaller milestones so that each is independently verifiable and
so that the application can be built incrementally without a wholesale rewrite.

- **02A — Foundation (complete):** portable build and test foundation. Establish a portable Core project
  targeting the selected supported framework, create the smallest useful test project referencing
  Core, establish a reproducible build and test command, add one minimal infrastructure test,
  confirm the project builds and the test executes on macOS ARM64.
- **02B — G-code parsing (complete):** migrate only the parser and necessary data structures. Establish
  behavioral regression tests. Plan and results: `docs/planning/phases/02b-gcode-parsing.md`.
- **02C — GRBL response parsing:** parse `ok`, errors, alarms and status messages.
- **02D — Protocol state and emulator integration:** track controller state and modal information;
  characterize and integrate the emulator.

Only after those would command streaming, controller connection and UI integration be attempted.

## Phase 03 — Native desktop shell

- Establish a cross-platform UI and native ARM64 launch.

## Phase 04 — Serial integration and simulated connection

- Simulated transport, controller connection and status.

## Phase 05 — Minimum usable application

- Existing G-code, preview, streaming, pause, stop, origin and jogging.

## Phase 06 — Daily-driver functionality

- Raster, SVG, power/speed controls, settings and custom buttons.

## Phase 07 — Packaging, parity and validation

- Remaining features, platform builds, packaging and hardware validation.

## Phase gates

- **Feasibility:** evidence-backed audit, blockers, proposed architecture and next phase.
- **Backend:** portable components build and relevant tests pass.
- **Desktop shell:** application launches natively on the primary target.
- **Protocol:** emulator-backed tests verify supported behavior.
- **Minimum application:** end-to-end simulated workflow passes; physical execution remains separately gated.
- **Distribution:** platform matrix, packaging and human-supervised hardware validation documented.

Detailed acceptance criteria belong in individual phase documents. Record actual status in `MIGRATION.md`.

## Recommended implementation sequence

1.  **Confirm upstream and Git strategy.** Keep the fork as `origin` and add the original LaserGRBL
    repository as `upstream`. Do not introduce a submodule.
2.  **Choose a supported target framework with evidence.**
3.  **Get one portable project and one test project working.**
4.  **Migrate G-code parsing.**
5.  **Migrate GRBL response parsing.**
6.  **Characterize and integrate the emulator.**
7.  **Build the native UI around verified components.**
8.  **Introduce serial communication later.**

The biggest mistake at this point would be to ask the agent to "make LaserGRBL compile on modern
.NET." It could spend days producing compatibility shims and conditional compilation around a UI
that is ultimately being replaced. Instead, build the native application one verified capability at
a time, retaining the original application's behavior wherever it makes sense.