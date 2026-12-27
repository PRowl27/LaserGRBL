# ADR 0001 — Incremental cross-platform migration

Status: Proposed

## Context

LaserGRBL is reported to use legacy .NET Framework and Windows Forms, with Windows-specific helpers and native dependencies. The project targets native macOS ARM64 and Linux while preserving Windows support where feasible.

The actual repository and dependency graph have not been independently verified in this documentation refactor.

## Proposed decision

Prefer incremental migration of reusable behavior over a wholesale rewrite. Separate portable logic, GRBL protocol, serial transport, imaging and presentation as evidence supports those boundaries.

Preserve the original upstream reference and document divergence.

## Candidate technologies (not accepted)

- Modern supported .NET target framework.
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

## Acceptance / revisit

Accept after Phase 1 provides evidence and the project owner approves the approach. Revisit if source coupling, native dependencies, licensing or maintenance cost makes incremental migration impractical.
