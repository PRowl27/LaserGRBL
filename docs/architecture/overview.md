# Architecture overview

Status: Proposed; actual upstream structure requires verification.

## Objectives

Separate portable behavior from platform-specific implementation while preserving existing GRBL behavior, G-code compatibility and upstream synchronization where practical.

## Proposed dependency direction

``` text
Desktop UI
    |
Application / Core
    |--- G-code parsing and job logic
    |--- GRBL protocol
    |--- Imaging abstractions
    |--- Serial abstraction
             |
       Platform transport
```

The UI should not own protocol state or serial transport details. The protocol should not depend on WinForms or a specific UI framework. Keep imaging dependencies isolated where practical.

## Proposed repository layout

``` text
AGENTS.md
docs/
  planning/
  architecture/
    decisions/
  development/
  testing/
src/                 # New port code, when approved
tests/
scripts/
original/            # Only if the actual repository uses this reference layout
```

The original instructions proposed an `original/` Git submodule and separate `src/` tree. This has not been verified. Inspect the real fork layout before creating or moving directories. Alternatives include an upstream remote, branch, worktree or submodule; choose based on the actual repository.

## Proposed modules

- Core: portable application logic and job management.
- Protocol: GRBL protocol and G-code parsing, subject to verified source boundaries.
- Serial: transport abstraction and platform implementation.
- Imaging: raster/vector conversion.
- Desktop: cross-platform presentation.
- Tests: unit, regression, emulator and integration tests.

Do not create every module in advance. Introduce boundaries when evidence supports them.

## Open questions

- Existing module boundaries and UI coupling.
- Emulator integration strategy.
- Preview rendering requirements.
- Serial transport and async model.
- Target framework and UI framework.
- Packaging and upstream synchronization.

Record accepted decisions in `docs/architecture/decisions/`.
