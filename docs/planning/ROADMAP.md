# Cross-platform port roadmap

## Objective

Port LaserGRBL to native macOS Apple Silicon and Linux, while preserving Windows support where feasible. Build a maintainable fork, preserve upstream behavior and existing G-code compatibility, and minimize unnecessary divergence.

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

| Phase                               | Scope                                                                             | Status       |
|-------------------------------------|-----------------------------------------------------------------------------------|--------------|
| 1\. Feasibility                     | Verify source, dependencies, build requirements, emulator and migration strategy. | Not verified |
| 2\. Backend migration               | Extract reusable core, protocol and parsing; establish tests.                     | Not started  |
| 02A\.	Establish a portable build and test foundation | New projects build and tests execute on macOS ARM64 | Not started |
| 02B\.	Migrate existing G-code parsing behavior | Representative existing .nc files parse with regression tests | Not started |
| 02C\.	Migrate GRBL response parsing and state	| Protocol fixtures pass without hardware | Not started |
| 3\. Native desktop shell            | Establish cross-platform UI and native ARM64 launch.                              | Not started  |
| 4\. Serial and GRBL integration     | Simulated transport, controller connection and status.                            | Not started  |
| 5\. Minimum usable application      | Existing G-code, preview, streaming, pause, stop, origin and jogging.             | Not started  |
| 6\. Daily-driver features           | Raster, SVG, power/speed controls, settings and custom buttons.                   | Not started  |
| 7\. Feature parity and distribution | Remaining features, platform builds, packaging and hardware validation.           | Not started  |

This ordering is a proposed decomposition of the original four-phase plan, not a commitment to rewrite or an estimate of elapsed time. UI and serial work may overlap after architecture decisions are accepted.

## Phase gates

- Feasibility: evidence-backed audit, blockers, proposed architecture and next phase.
- Backend: portable components build and relevant tests pass.
- Desktop shell: application launches natively on the primary target.
- Protocol: emulator-backed tests verify supported behavior.
- Minimum application: end-to-end simulated workflow passes; physical execution remains separately gated.
- Distribution: platform matrix, packaging and human-supervised hardware validation documented.

Detailed acceptance criteria belong in individual phase documents. Record actual status in `MIGRATION.md`.
