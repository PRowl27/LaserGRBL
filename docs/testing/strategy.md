# Testing and hardware validation

## Default: no physical hardware

Automated work must use mocks or a confirmed simulated endpoint. Physical hardware is disconnected or isolated during autonomous work.

The controller for tests is **simulated GRBL**: GRBL's real 1.1h firmware built as a normal program. `docs/development/building.md` shows how to build it. It replaces the original's `Grblv11Emulator`, which covers only part of GRBL 1.1 and does not run outside Windows (`docs/planning/PORTING_AUDIT.md` §5).

What the simulated GRBL cannot show:

- **Buffer overflow.** It never loses bytes, so tests must check themselves that at most 127 bytes are unanswered.
- **Real serial timing, USB failures, motors, switches and the laser itself.** A position that is kept in simulation only shows that GRBL
  counts correctly, not that motors lose no steps.

It has been verified on macOS Apple Silicon and on Linux x64 (GitHub). Tests that need it and cannot run are reported as skipped, never as passed.

Failures are tested with a scripted controller that gives any answer at any time (Phase 04).

## Test layers

1.  Unit tests: parsers, state transitions, calculations and transformations.
2.  Protocol tests: responses, acknowledgments, buffering, error handling, status and connection lifecycle.
3.  Simulated GRBL: whole jobs, pause, resume, stop and recovery.
4.  Regression tests: representative existing G-code and image processing outputs, compared with the results of the original code. See below.
5.  Platform tests: native builds and runtime checks on supported platforms.
6.  Hardware validation: separate human-controlled activity.

## Window tests

`Desktop.Tests` opens the real window on a screen that exists only in memory (`Avalonia.Headless`). Tests with a window belong to the
`HeadlessSession` collection, because Avalonia can only run once per process.

## Protocol tests

`Protocol.Tests` uses two controllers, and never a real port:

- **`ScriptedController`** answers what the test says, on a clock that only the test moves (`FakeTime`), so nothing waits in real time. It also checks
  that at most 127 bytes are unanswered.
- **`SimulatedGrblProcess`** starts `grbl_sim.exe`. Tests marked `[SimulatedFact]` are reported as skipped if it was not built.

`SerialPortTests` opens virtual terminals that it creates itself (`openpty`), with a scripted controller at the other end. It checks the name before
opening one. Windows has none, so these tests are skipped there.

For jobs, `JobRig` makes the scripted controller behave as GRBL does at a pause and a reset, and `SimulatedJob` runs whole jobs on the simulated GRBL.
Its `Recording` has the position and the laser output every 0.01 s. `JobRunnerTests.RandomSequences` names the seed when it fails.
`SimulatedGrblProcess.Room` limits how many simulators run at the same time: each one keeps two processors busy.

## Comparing with the original

`Core.Tests` runs the port on G-code fixtures and compares the results with recordings of the original LaserGRBL. The rules for comparing numbers are in `docs/planning/phases/02b-gcode-parsing.md`.

To add a case:

1.  Add a `.nc` file to `lasergrbl-native/tests/Core.Tests/Fixtures/` and a line to the list in `ParserReport.cs`.
2.  Run `lasergrbl-native/tests/UpstreamOracle/record.sh` and read the new recording. It shows what the original does, which is not always right.
3.  Run the tests.

Use only lines that GRBL accepts; a test checks this.

## Comparing with GRBL

GRBL 1.1h is the reference where the original is wrong. `GrblBehaviorTests.cs` covers those cases, including the defects D1 to D12 of the original.

`check-cases.txt` in `lasergrbl-native/tests/SimulatedGrbl/` lists short programs, and `check-cases.expected.txt` has GRBL's first error for each. To add a case:

1.  Add a line to `check-cases.txt`, with `|` between G-code lines. A valid arc or `M0` can only be on the last line.
2.  Run `build.sh` once, then `record-check.sh`.
3.  Run the tests.

## Platform matrix

Record actual status rather than assuming portability:

| Target      | Build               | Tests               | Launch     | Simulated GRBL | Hardware       |
|-------------|---------------------|---------------------|------------|----------------|----------------|
| macOS ARM64 | Passed (2027-01-02) | Passed (2027-01-02) | Confirmed by the project owner | Port tested against it, 04 to 06A (2027-01-02) | Not authorized |
| Linux x64   | Passed, 05 (GitHub) | Passed, 05 (GitHub) | Not tested | Port tested against it, 04 and 05 (GitHub, 2027-01-02) | Not authorized |
| Windows x64 | Passed, 05 (GitHub) | Passed, 05 (GitHub) | Not tested | Not tested: these tests are skipped | Not authorized |

## Verification by task type

- Documentation: paths, links and consistency.
- Core code: relevant builds and tests.
- Protocol and job control: scripted controller and simulated GRBL.
- Serial: virtual terminal only.
- UI: platform build and launch where available.
- Release: full supported platform matrix, packaging and separately approved hardware validation.

## Hardware validation gate

The procedure is part B of `docs/planning/phases/v0.1-release.md`.

Before physical testing:

- Explicit human authorization and approved test procedure.
- Confirm machine identity, workspace, emergency stop and supervision.
- Review G-code and operating constraints.
- Begin with non-emitting or otherwise safe checks as appropriate.
- Record results and limitations.
- Never automatically execute physical machine commands.

## Reporting

Report passed, failed, skipped and unavailable tests separately. Cross-compilation alone does not prove runtime compatibility. Success in simulation does not prove hardware behavior.
