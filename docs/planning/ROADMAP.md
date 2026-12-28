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
| 01B — Upstream, framework and architecture decisions | Confirm upstream baseline, select target framework, accept architecture | **Pending** — see `docs/architecture/decisions/` |
| 02A — Portable build and test foundation | New projects build and tests execute on macOS ARM64 | **Pending** |
| 02B — G-code parsing and regression tests | Existing `.nc` files parse with regression tests | **Pending** |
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

- Repository state: branch `port-to-native`, HEAD `82efe07`, 751 `.cs` files in `LaserGRBL/`.
- Upstream reference: `origin` = fork, `upstream` = arkypita/LaserGRBL. No submodule.
- Baseline build: **FAILED** — `.NET Framework 4.0` reference assemblies unavailable on macOS.
- Native skeleton: `lasergrbl-native/` builds (Avalonia 12.2.2 on macOS ARM64) but is disconnected.
- Emulator: `Grblv11Emulator` implements the full GRBL v1.1 protocol; portable but has no test hook.
- Test project: placeholder — `netcoreapp3.1` + `UseWindowsForms=true`, not referenced from `.sln`.
- Hardware: **not connected**; no commands sent to physical GRBL.

**Why Phase 01 is not marked "verified":** the audit has substantial findings, but several explicit
questions require approval — target framework, UI framework, serial implementation, imaging,
repository layout, upstream tracking. These are recorded as open decisions in
`docs/architecture/decisions/`.

## Phase 02 — Backend migration

Phase 02 is deliberately split into smaller milestones so that each is independently verifiable and
so that the application can be built incrementally without a wholesale rewrite.

- **02A — Foundation:** portable build and test foundation. Establish a portable Core project
  targeting the selected supported framework, create the smallest useful test project referencing
  Core, establish a reproducible build and test command, add one minimal infrastructure test,
  confirm the project builds and the test executes on macOS ARM64.
- **02B — G-code parsing:** migrate only the parser and necessary data structures. Establish
  behavioral regression tests.
- **02C — GRBL response parsing:** parse `ok`, errors, alarms and status messages.
- **02D — Protocol state and emulator integration:** track controller state and modal information;
  characterize and integrate the emulator.

Only after those would command streaming, controller connection and UI integration be attempted.

## Phase 03 — Native desktop shell

- **03A — UI foundation:** establish a cross-platform UI and native ARM64 launch.
- **03B — Serial integration:** simulated transport, controller connection and status.

## Phase 04 — Minimum usable application

- Existing G-code, preview, streaming, pause, stop, origin and jogging.

## Phase 05 — Daily-driver features

- Raster, SVG, power/speed controls, settings and custom buttons.

## Phase 06 — Feature parity and distribution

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