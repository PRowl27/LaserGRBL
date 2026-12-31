# ADR 0001 — Incremental cross-platform migration

**Status:** Accepted by the project owner on 2026-12-30.

## Context

LaserGRBL uses .NET Framework 4.0 and Windows Forms, with Windows-specific helpers and native dependencies. The project targets native macOS ARM64 and Linux while preserving Windows support where feasible.

The evidence is in `docs/planning/PORTING_AUDIT.md`.

## Decision

Prefer incremental migration of reusable behavior over a wholesale rewrite. Separate portable logic, GRBL protocol, serial transport, imaging and presentation as evidence supports those boundaries.

Preserve the original upstream reference and document divergence.

## Technologies

The target framework is `net11.0`, accepted on 2026-12-30; see `docs/architecture/overview.md`.

Candidates, not accepted:

- Avalonia for cross-platform desktop UI.
- SkiaSharp or other verified cross-platform rendering alternatives.
- Cross-platform serial abstraction and emulator-backed tests.

## Alternatives

- Compatibility layer or virtualized Windows.
- New frontend using selected existing backend components.
- Separate platform-specific interfaces.
- Full rewrite.

## Decision criteria

- Native Apple Silicon support.
- Linux and Windows compatibility.
- Behavioral fidelity.
- Maintainability and upstream synchronization.
- Dependency and licensing compatibility.
- Testability without hardware.
- Migration effort.

## Consequences

Incremental migration may temporarily maintain multiple project structures. Some upstream code may require adapters or extraction. Compatibility claims require platform-specific verification.

## Revisit

Revisit if source coupling, native dependencies, licensing or maintenance cost makes incremental migration impractical.
