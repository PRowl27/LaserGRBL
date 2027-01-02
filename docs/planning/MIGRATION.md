# Migration log

**Status:** Phases 01, 02A, 02B, 02C and 03 complete. Phase 04 works on macOS and Linux and has one open point. Phase 05 works in simulation on macOS and Linux. Phase 06A works on macOS. All later phases are planned in `ROADMAP.md`.

## Handoff

- **Next action:** see whether the tests of 06A pass on Linux, in the workflow. Then Phase 06B, the window,
  `docs/planning/phases/06-connection-and-operation.md`, when the project owner asks for it.
- **macOS in the workflow:** the project owner decided on 2027-01-02 that the tests on the local Mac are enough. That job may fail for lack of a free Mac.
- **To confirm:** the recommended decisions R12 and R13 in `ROADMAP.md`, each before the phase named there.
- **Target machine:** Genmitsu Cubiko with the 5.5 W laser attachment; see `ROADMAP.md`.
- **Needed to finish Phase 04:** the text that its controller prints at the start and for `$I` and `$$`, and whether the laser was fitted. The project
  owner does not have the machine available at the moment (2027-01-01).
- **Migrated so far:** the G-code parser and file analysis. **New:** a viewer for G-code files, and the GRBL connection, job control, serial port and machine actions without a user interface.
- No hardware has been connected, and no commands have been sent to a physical GRBL controller.

### Intended differences from the original in jobs

| Subject | Original | Port | Decision |
|---|---|---|---|
| `error:n` during a job | Counts it and goes on | Stops | R5 |
| Stop | Abort lets the buffered moves finish with the laser on | Pause, reset, restore the origin | R6, R17 |
| `$32=0` | Job starts | Refused | R7 |
| End of a job | Also moves Z to 0 | `M5`, then X0 Y0 only | R8 |
| Lines that GRBL refuses, and `$` lines | Sent | The job does not start | R9 |
| `$30`, `$31` unknown or wrong | Not checked | Refused | R16 |

### Left out of the migrated files

| Upstream code | Needed by |
|---|---|
| `GrblCommand`: `SetResult`, `Status`, `GetResult`, `GetToolTip`, `SetSending` | Replaced in 04 by `CommandResult` |
| `GrblMessage` and the descriptions (`CSVD`) | Replaced in 04 by `GrblResponse` and `GrblTexts` |
| `GrblConfST`, which supplies the maximum rate. It limits the rate to 1–2,000,000 mm/min. Its fallback for unusual values reads numbers in the system language (`Core/GrblCore.cs:3864`). | 04 reads the rate (`GrblSettings`); using it for the time estimate is open |
| `GrblFile`: loading thread, events, `InUse`, drawing, and the constructor that takes a range | Replaced in 03 by `Toolpath` and `Desktop` |
| `GrblCommand`: colors, icons and log text | 06 |
| The link to the 3D preview; `GetCurrentAlpha`; `RulerStepCalculator` | Not needed: replaced in 03 |
| `GrblFile`: saving, raster and SVG conversion | 07, 08 |
| `GrblFile`: test patterns | Not planned |

## Verification summary

Checked 2026-12-31 to 2027-01-02 on macOS 27.2, Apple Silicon. Commands are in `docs/development/building.md`.

| Check | Result |
|---|---|
| Upstream source | `LaserGRBL/`, `LaserGRBL.Tests/` and `LaserGRBL.sln` are identical to `upstream/master` (`1f9337b`) |
| Solution build | **Passed**: eight projects, 0 warnings, 0 errors |
| Tests | **830 passed**, 0 failed, 0 skipped (2027-01-02). 18 of them use the simulated GRBL. |
| Port compared with the original | **Same results** in three languages, on lines that GRBL accepts and without a known defect |
| Port compared with GRBL 1.1h | **Same first error** on 245 recorded programs |
| Upstream build, as published | **Failed**: MSB3644, no .NET Framework 4.0 reference assemblies |
| Upstream build, with Mono's reference assemblies | **Passed**. Gives a library to compare against, not a working application. |
| Desktop application launch | **Confirmed** by the project owner on macOS. Not launched on Linux or Windows. |
| Original's emulator | Not run. It depends on Windows APIs. It will not be ported. |
| Simulated GRBL 1.1h | Builds and runs with `lasergrbl-native/tests/SimulatedGrbl/build.sh` on macOS |
| Automatic tests on GitHub, commit `58b3a7d` (Phase 04) | **Passed** on Linux, with the simulated GRBL, and on Windows, without it. The macOS job was still waiting for a free Mac when this was written. It last passed for `6b15cb2` (Phase 03). GitHub cancels it after 15 minutes of waiting, and the whole run is then marked as failed. |
| Automatic tests on GitHub, commit `5577cc3` (Phase 05) | **Passed** on Linux, with the simulated GRBL, and on Windows, without it. macOS did not run: no Mac was free. |
| Linux and Windows | Tests passed on GitHub. The application was not launched. |
| Hardware | Not connected |

## Log

Newest first. Each entry gives the objective, files changed, results and decisions.

### 2027-01-02 — Phase 06A: Foundations of operation (on macOS)

- **Objective:** everything that the window of 06B needs, without the window. The project owner approved splitting Phase 06.
- **Added:** `SerialPorts.cs`, `MachineActions.cs`, `AppSettings.cs`, `TrafficLog.cs` and `KeepAwake.cs` in `lasergrbl-native/src/`, and their tests.
- **Dependency added:** `System.IO.Ports` 11.0.1, as accepted in R4. .NET has no serial port without it.
- **Results:** 61 new tests passed on macOS. Details and differences from the plan are in `docs/planning/phases/06-connection-and-operation.md`, section
  *Result of 06A*.
- **Not tested:** hardware. Only virtual terminals that the tests created were opened. Linux runs with the next push.

### 2027-01-01 — Phase 05: Job control (in simulation, on macOS)

- **Objective:** send a whole file, pause, resume and stop it, and handle every failure in the same way.
- **Added:** `JobCheck.cs`, `JobRunner.cs`, `JobProgress.cs` and `PowerScale.cs` in `lasergrbl-native/src/Protocol/`; `JobCheckTests.cs`, `JobRunnerTests.cs`,
  `JobRig.cs` and `SimulatedJobTests.cs` in `lasergrbl-native/tests/Protocol.Tests/`.
- **Changed:** `GrblConnection` sends the lines of a job. `ControllerState` also has the coordinate system, the number of restarts and statuses, and
  `PositionDoubtful`. `GrblFile` remembers its powers, highest feed rate, line numbers and `$` lines.
- **Dependencies added:** none.
- **Results:** 132 new tests passed. The tests with the simulated GRBL passed 3 times in a row. Details and differences from the plan are in
  `docs/planning/phases/05-job-control.md`, section *Result*.
- **First runs on GitHub:** 1 of 314 tests failed on Linux, because the clock of the simulator stopped on a busy computer. With that fixed, Linux and
  Windows passed with commit `52bb65b` and macOS failed. Four more faults of the simulator are fixed since then in
  `docs/planning/phases/attachments/grbl-sim-fixes.patch`. With them, Linux and Windows passed with commit `5577cc3`; macOS did not run, because no Mac
  was free. They are listed in the plan of the phase.
- **Not tested:** hardware. No machine was connected and no real port was opened.

### 2027-01-01 — Phase 04: Controller protocol (one open point)

- **Objective:** understand everything that GRBL 1.1 says, keep its state, and send single commands safely.
- **Added:** in `lasergrbl-native/src/Protocol/` the answers and their parser, the state, settings, compatibility, line rules and `GrblConnection`; unchanged
  copies of two more tables in `CSV/`; the test project `lasergrbl-native/tests/Protocol.Tests/`.
- **Changed:** `.github/workflows/tests.yml` builds the simulated GRBL on Linux and macOS. On Linux this worked at the first try.
- **Dependencies added:** none.
- **Results:** 182 new tests passed on macOS, 8 of them against the simulated GRBL. Details and differences from the plan are in
  `docs/planning/phases/04-controller-protocol.md`, section *Result*.
- **Open:** the text of the real controller. No hardware was connected and no real port was opened.

### 2027-01-01 — Plans for 04, 05 and v0.1 revised (documentation only)

- **Objective:** define what the plans left open before protocol code is written. No application code was changed, and no application test was
  run.
- **04:** command lifecycle, compatibility states, line rules, inches, and the state of the simulator per platform.
- **05:** power in percent with `$30` and `$31`; what pause, reset and stop keep; more tests with interrupted movements.
- **06:** follows 04 and 05. **v0.1:** a table to check the power values of each file against the machine.
- **Observed in the simulated GRBL, on macOS only:** `\r\n` gives two `ok`; a line of 80 characters gives `error:11`; `?` acts inside a line;
  `$13=1` changes position, offset and feed but not settings and power; `$30` not greater than `$31` gives full power even for `S0`; a reset
  goes back to `G54`; position kept and origin restored in 7 of 7 stops.
- **Not established:** whether the simulator works on Linux.
- No earlier accepted decision was changed.
- **Accepted by the project owner** on the same day: R4 to R11 and R14 to R16, as recommended; R17 changed to "always restore
  the origin", to be revisited after the hardware test, and building the simulated GRBL in the
  workflow on Linux and macOS. For R10 the plan now says who writes the settings file.

### 2026-12-31 — Phase 03: Viewer (complete)

- **Objective:** a window that opens a G-code file and shows its toolpath, size, power, time and problems.
- **Subdivided** into 03A, everything without a window, and 03B, the window.
- **Added:** `Toolpath.cs` in `Core`; the view model, drawing, view and window in `Desktop`; `GrblTexts.cs` and `CSV/error_codes.csv`, an
  unchanged copy, in `Protocol`; the test project `lasergrbl-native/tests/Desktop.Tests/`.
- **Dependencies added:** `SkiaSharp` 3.119.4, which Avalonia already brought; for tests `Avalonia.Headless` and `Avalonia.Skia` 12.2.2.
- **Results:** 1 million moves are drawn in 0.37 s. Details are in `docs/planning/phases/03-viewer.md`.
- **Decisions:** R1 to R3 are accepted, because the project owner started the phase.
- **Checked by the project owner:** the application on macOS. A comparison with the original showed that power was not
  visible in the preview, and that Fit and zoom showed the wrong part on a Retina screen. Both are corrected.
- **No automatic test:** the file dialog, drag and drop, pinching.

### 2026-12-31 — Phase 02C: Parser corrections (complete)

- **Objective:** read G-code as GRBL 1.1h does, report the lines that it refuses, and run the tests automatically.
- **Code**, in `lasergrbl-native/src/Core/GCode/`: new `GrblCheck.cs`; changes in `GrblCommand.cs`, `StateBuilder.cs` and `GrblFile.cs`. D1 to D3
  and D5 to D12 are fixed. A line that GRBL refuses changes nothing and appears in `GrblFile.Problems`. Loading can be cancelled.
- **Tests:** new `lasergrbl-native/tests/SimulatedGrbl/`, which builds GRBL and records its answers. `KnownDefectTests.cs` is now
  `GrblBehaviorTests.cs`. Seven fixtures contained lines that GRBL refuses; they were changed and recorded again.
- **Added:** `.github/workflows/tests.yml`. It has not run yet.
- **Changed:** `docs/planning/phases/attachments/grbl-sim-fixes.patch`. The simulator garbled about 1 line in 1,000; this is fixed.
- **Dependencies added:** none.
- **Results:** all acceptance criteria are met on macOS ARM64. Linux and Windows were not tested. Details and the differences from
  the plan are in `docs/planning/phases/02c-parser-corrections.md`.

### 2026-12-31 — Roadmap revision and sample file

- **Objective:** plan all remaining phases in enough detail that implementing them needs few decisions, and update the sample.
- **Sample:** `sample_gcode/sailfish_point.nc` now uses 50% power, 2000 mm/min and 0.1 mm between lines. 50% is `S500`, assuming a
  controller with `$30=1000`. **This is not confirmed for the target machine;** see `ROADMAP.md`. All 3,047 power values were multiplied by 2.5. The recording was made again and the case with
  a restored feed rate removed, so there are 32 cases and 127 tests.
- **Documents:** new `ROADMAP.md` and nine plans in `docs/planning/phases/`. Old numbers 02C and 02D are now 04, 04 is 06, 05 is 03 and 05,
  and 06 is 07 and 08.
- **Accepted by the project owner:** the phase order and fixing the parsing errors first; a simulated GRBL instead of the original's
  emulator; automatic tests on GitHub; an open list of postponed features.
- **Found by running GRBL's own firmware in simulation:**
  - With `$32=0`, a paused job leaves the laser on. With `$32=1` it is off.
  - The original's Abort lets the buffered moves finish with the laser on.
  - A reset while moving gives `ALARM:3`. After a pause it does not. Every reset clears the `G92` offset.
  - GRBL refused every `G1` line of the old sample, because it had no feed rate. It accepts the new one.
- **Found by running the original's SVG converter:** 12 errors, listed in `phases/08-svg-import.md`.
- **Added:** `docs/planning/phases/attachments/grbl-sim-fixes.patch`, which makes the simulator reliable on macOS.
- **Not tested:** Linux, Windows, launching the application, hardware.

### 2026-12-30 — Phase 02B: G-code parsing and regression tests (complete)

- **Objective:** move the original's G-code parser, modal state and file analysis into `Core`, and prove that they give
  the same results.
- **Migrated** into `lasergrbl-native/src/Core/GCode/`: `GrblCommand.cs`, `StateBuilder.cs`, `GrblFile.cs` (loading,
  analysis and ranges) and `MathHelper.cs`. Each file names its upstream source and what changed.
- **Tests added** in `lasergrbl-native/tests/Core.Tests/`: a comparison with recorded results of the original, one test
  per known defect, and tests of the file loader. `lasergrbl-native/tests/UpstreamOracle/record.sh` makes the
  recordings; see `docs/development/building.md`.
- **Removed:** the Phase 02A placeholders `Foundation.cs`, `Class1.cs` (in `Core`) and `FoundationTests.cs`.
- **Dependencies added:** none.
- **Differences from the original:**
  - **Approved fix, D4:** upper-casing no longer depends on the system language. The original sends `İ` instead of `I`
    on Turkish systems.
  - Times are not rounded to a millisecond per command, as accepted earlier.
  - A file that cannot be read gives an error. The original only logs it and keeps the lines read so far.
  - The maximum rate and the PWM setting are passed in instead of read from application settings.
- **Found:** two more defects of the original, D11 and D12. They are ported unchanged, with tests, like the others.
- **Results:** all acceptance criteria are met on macOS ARM64. Linux and Windows were not tested. Details are in
  `docs/planning/phases/02b-gcode-parsing.md`.

### 2026-12-30 — Review after Phase 02A

- **Objective:** check the work so far, fix clear errors and prepare Phase 02B. No migration code was written.
- **Code fixes:**
  - `lasergrbl-native.slnx` was empty, so building the solution succeeded without building anything. It now lists
    all six projects.
  - The 02A test compared the text `net11.0` with a hard-coded copy, so it checked nothing about the build. It now
    checks the framework that `Core` was compiled for.
- **Document fixes:** `PORTING_AUDIT.md`, `RISKS.md`, `building.md` and `overview.md` were checked against the
  source and rewritten. The audit marks each correction. The most important ones:
  - Feed hold is byte `0x21`, not `0x1F`.
  - Neither USB serial implementation in the repository works on macOS as it stands. `libusb` is not involved.
  - Three NuGet packages proposed as alternatives do not exist.
  - The original stores settings and projects with `BinaryFormatter`, which was removed from .NET.
  - The emulator covers part of GRBL 1.1, not all of it, and does not run outside Windows.
  - The original does compile on macOS, so Phase 02B can compare against it.
- **Other document changes:** `ROADMAP.md` has current statuses, and its detail sections now use the same phase
  numbers as its table. The platform matrix in `docs/testing/strategy.md` shows actual results.
- **Added:** `docs/planning/phases/02b-gcode-parsing.md`, including ten parsing defects found by running the
  original, and `sample_gcode/sailfish_point.nc`, a raster job supplied by the project owner.
- **Decisions accepted by the project owner:**
  - `net11.0` is the target framework.
  - `docs/architecture/decisions/0001-incremental-port.md` is accepted.
  - Phase 02B ports the original's parsing defects unchanged, each with a test, and fixes only D4. The others must be
    decided before Phase 05.
  - Job time estimates may differ from the original's, because .NET 11 is more exact.
- **Next action:** Phase 02B.

### 2026-12-27 — Phase 02A: Foundation (complete)

- **Objective:** a portable `Core` project with a test project that references it, and repeatable build and test
  commands on macOS ARM64.
- **Files added:** `lasergrbl-native/src/Core/Foundation.cs`, and `Core.Tests.csproj` and `FoundationTests.cs` in
  `lasergrbl-native/tests/Core.Tests/`.
- **Dependencies added (tests only):** `Microsoft.NET.Test.Sdk` 17.11.1, `xunit` 2.9.2,
  `xunit.runner.visualstudio` 2.8.2, `coverlet.collector` 6.0.2.
- **Results:** `Core` builds; 1 infrastructure test passed (`CoreProjectIsBuildableAndReferenced`).
- **Decisions:** none accepted at that point. `net11.0` with Avalonia 12.2.2 was the working proposal.

### 2026-12-27 — Phase 01: Feasibility (complete)

- **Objective:** verify the source, dependencies, build requirements, emulator and migration strategy.
- **Results:** `docs/planning/PORTING_AUDIT.md` and `docs/planning/RISKS.md`.
- **Decisions:** none accepted.
