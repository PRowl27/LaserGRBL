# Testing and hardware validation

## Default: no physical hardware

Automated work must use mocks or a confirmed emulator endpoint. Physical hardware is disconnected or isolated during autonomous work.

`Grblv11Emulator` covers part of GRBL 1.1 and does not run outside Windows yet. `docs/planning/PORTING_AUDIT.md` §5 lists what it supports. A passing emulator test does not prove correct error handling.

## Test layers

1.  Unit tests: parsers, state transitions, calculations and transformations.
2.  Protocol tests: responses, acknowledgments, buffering, error handling, status and connection lifecycle.
3.  Emulator integration: simulated controller communication, pause/resume/stop and recovery where supported.
4.  Regression tests: representative existing G-code and image processing outputs, compared with the results of the original code. `docs/development/building.md` explains how to build the original for this.
5.  Platform tests: native builds and runtime checks on supported platforms.
6.  Hardware validation: separate human-controlled activity.

## Platform matrix

Record actual status rather than assuming portability:

| Target      | Build               | Tests               | Launch     | Emulator   | Hardware       |
|-------------|---------------------|---------------------|------------|------------|----------------|
| macOS ARM64 | Passed (2026-12-30) | Passed (2026-12-30) | Not tested | Not tested | Not authorized |
| Linux x64   | Not tested          | Not tested          | Not tested | Not tested | Not authorized |
| Windows x64 | Not tested          | Not tested          | Not tested | Not tested | Not authorized |

## Verification by task type

- Documentation: paths, links and consistency.
- Core code: relevant builds and tests.
- Protocol/serial: emulator tests and regression checks.
- UI: platform build and launch where available.
- Release: full supported platform matrix, packaging and separately approved hardware validation.

## Hardware validation gate

Before physical testing:

- Explicit human authorization and approved test procedure.
- Confirm machine identity, workspace, emergency stop and supervision.
- Review G-code and operating constraints.
- Begin with non-emitting or otherwise safe checks as appropriate.
- Record results and limitations.
- Never automatically execute physical machine commands.

## Reporting

Report passed, failed, skipped and unavailable tests separately. Cross-compilation alone does not prove runtime compatibility. Emulator success does not prove hardware behavior.
