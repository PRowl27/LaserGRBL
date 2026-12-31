# Phase 01 — Feasibility and repository audit

**Status:** complete. Findings are in `docs/planning/PORTING_AUDIT.md`, re-verified 2026-12-30.

## Objective

Verify the existing LaserGRBL source, determine cross-platform migration blockers and produce an evidence-based implementation plan. Do not start the port itself.

## Scope

- Locate the upstream reference and confirm revision, layout and cleanliness.
- Inspect solution and project files, target frameworks and build requirements.
- Inventory managed and native dependencies.
- Locate Windows-specific APIs, registry access, P/Invoke, native DLL imports and UI-coupled business logic.
- Identify reusable G-code processing, protocol, emulator, image processing and job-management code.
- Verify existing tests and emulator capabilities.
- Attempt a baseline build where the environment supports it.
- Evaluate framework, UI, serial, imaging and packaging alternatives.
- Recommend an incremental architecture and ordered next phase.

## Constraints

- Preserve original GRBL behavior where practical.
- Do not rewrite algorithms unnecessarily.
- Maintain existing G-code compatibility.
- Target native Apple Silicon, not Rosetta or Wine, for the port.
- Preserve Windows compatibility where feasible.
- Do not connect to physical hardware.
- Do not modify the upstream reference.
- No wholesale rewrite, broad formatting or dependency upgrades merely to make the audit look successful.

## Tasks

1.  Confirm repository root, upstream reference path and revision.
2.  Capture baseline Git status and relevant build environment.
3.  Inventory project files, frameworks and build tools.
4.  Classify dependencies and source areas with evidence.
5.  Verify suspected native and Windows-specific blockers.
6.  Inspect emulator and test project relationships.
7.  Attempt an unmodified baseline build if feasible; record actual output.
8.  Evaluate candidate target frameworks and UI/serial/imaging approaches.
9.  Identify risks, licensing considerations and cross-platform validation needs.
10. Recommend the smallest useful Phase 2 with explicit acceptance criteria.

## Deliverables

Update:

- `docs/planning/PORTING_AUDIT.md`
- `docs/architecture/overview.md`
- `docs/development/building.md` (only verified environment and commands)
- `docs/planning/RISKS.md`
- Proposed next-phase plan, if justified.

## Acceptance criteria

- Major projects and dependencies accounted for.
- Claims classified as verified, source-reported or unverified.
- Baseline build result recorded, or reason it could not run.
- Emulator capabilities and limitations documented.
- Proposed architecture and blockers explained.
- No unauthorized upstream or hardware changes.
- Findings and remaining unknowns clearly separated.

## Completion report

List files inspected, commands run, results, modifications, blockers, risks and recommended next action. Stop after this phase. Do not begin migration without authorization.
