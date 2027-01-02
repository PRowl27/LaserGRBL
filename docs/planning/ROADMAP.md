# Cross-platform port roadmap

**Objective:** port LaserGRBL to native macOS Apple Silicon and Linux and keep Windows support where feasible. Build a
maintainable fork, preserve upstream behavior and G-code compatibility, and avoid unnecessary divergence.

**Revised 2026-12-31.** This version replaces the earlier phases 02C to 07. **Revised 2027-01-01:** details for 04, 05 and v0.1, and the
proposals R14 to R17. No accepted decision was changed. **2027-01-02:** 06 is split into 06A and 06B. On the same day the project owner accepted R4 to R11 and R14 to R17, R17 in a changed form.

## How to use these plans

The hard decisions are made here and in the phase plans, so that implementing a phase means following its steps in
order. When implementing:

1. Read `AGENTS.md`, this file and the plan of the assigned phase. A plan names every other section it needs.
2. Do the steps in order. Each step ends with a check. Do not start the next step while that check fails.
3. If the source, a test or a library contradicts the plan, stop that step. Report it and propose the smallest change to
   the plan. Do not work around it.
4. Record results in `MIGRATION.md`, set the status below, and stop at the end of the phase.

Facts in the plans are marked where the source matters: **run** means seen when running the original, GRBL or a test
program; **source** means read in the code. Unmarked design statements are decisions.

## Phases

| Phase | Result | Status |
|---|---|---|
| 01 — Feasibility | Repository and dependency audit | **Complete**: `PORTING_AUDIT.md` |
| 01B — Baseline and architecture | Upstream baseline `1f9337b`, `net11.0`, incremental port | **Complete** |
| 02A — Build and test foundation | Portable projects that build and test | **Complete**: `MIGRATION.md` |
| 02B — G-code parsing | The original's parser, with regression tests | **Complete**: `phases/02b-gcode-parsing.md` |
| [02C — Parser corrections](phases/02c-parser-corrections.md) | Known parsing errors fixed; tests run automatically | **Complete** |
| [03 — Viewer](phases/03-viewer.md) | Opens a file and shows its toolpath, size and time | **Complete** |
| [04 — Controller protocol](phases/04-controller-protocol.md) | Understands everything GRBL 1.1 says; talks to a simulated GRBL | **Works on macOS and Linux.** Open: text of the real controller |
| [05 — Job control](phases/05-job-control.md) | Sends, pauses and stops a job in simulation | **Works on macOS and Linux, in simulation** |
| [06A — Foundations of operation](phases/06-connection-and-operation.md) | Serial port, machine actions, saved settings, traffic log | **Works on macOS, in simulation.** Open: the same tests on Linux |
| [06B — Window for operation](phases/06-connection-and-operation.md) | Connecting, jogging, origin, framing and running a job in the window | Pending |
| [v0.1 — First release](phases/v0.1-release.md) | Packages, then a hardware test run by the project owner | Pending |
| [07 — Raster import](phases/07-raster-import.md) | Images become G-code | Pending |
| [08 — SVG import](phases/08-svg-import.md) | Drawings become G-code | Pending |
| [09 — Everyday functions](phases/09-everyday-functions.md) | Live power and speed, custom buttons, resume, Windows package | Pending |

Each phase needs the one before it, with two exceptions: 03 and 04 both need only 02C, and 08 does not need 07.

**Why this order:** the corrected parser comes first because preview, framing and the checks before a job all use it. The
viewer is useful without a machine. Protocol and job control are finished in simulation before any code can open a real
port.

## Success criteria for v0.1

| # | Criterion | Delivered by |
|---|---|---|
| 1 | Launches natively on macOS and Linux | 03, v0.1 |
| 2 | Recognizes a Genmitsu or other GRBL 1.1 controller | 04, 06 |
| 3 | Connects to it | 06 |
| 4 | Loads an existing `.nc` file | 02B, 02C |
| 5 | Displays its toolpath | 03 |
| 6 | Runs it, with pause and stop verified on hardware under human control | 05 in simulation, v0.1 on hardware |

## Decisions

**Accepted** by the project owner: `net11.0`, ADR 0001 (incremental port), the phase order above, fixing the parsing
errors before the viewer, a simulated GRBL instead of the original's emulator, automatic tests on GitHub, an open list
of postponed features, R1 to R3 by starting Phase 03, and on 2027-01-01 R4 to R11, R14
to R17 and building the simulated GRBL in the workflow on GitHub.

**Recommended, still open:** R12 and R13. The plans are written on the basis of these. The project owner can confirm or change them
before the phase in the last column starts. The table also keeps the accepted ones with their reasons.

| # | Subject | Recommendation | Reason | Phase |
|---|---|---|---|---|
| R1 | User interface | Avalonia 12.2.2, already in the project | Builds here, and a window test without a screen passed (run). The alternative is one interface per system. | 03 |
| R2 | Drawing | SkiaSharp 3.119.4 into a bitmap, on a background thread | Avalonia already brings it. 1 million lines take 0.26 s (run). | 03 |
| R3 | View models | Written by hand, no MVVM package | Few screens; avoids a dependency | 03 |
| R4 | Serial library | `System.IO.Ports` 11.0.1 | Opens, reads, writes and closes correctly through a virtual terminal on this Mac (run). Published by Microsoft with macOS and Linux parts. | 06 |
| R5 | Error during a job | Stop the job | The original only counts errors and keeps going, so the rest is burned from a wrong position | 05 |
| R6 | Stop | Pause first, reset when the machine stands still, then restore the origin. No question first. | In simulation this kept the position in 9 of 9 runs. The original's Abort finishes the buffered moves with the laser on (3 of 3). | 05 |
| R7 | Laser mode off (`$32=0`) | Refuse to start a job | A pause then leaves the laser burning in place (3 of 3 in simulation), and `$32=0` is GRBL's default | 05 |
| R8 | End of a job | `M5`, then `G0 X0 Y0`. No Z move. | The original also sends `Z0`, which can drive a head into the work | 05 |
| R9 | Lines GRBL would refuse | Do not start the job; show the lines | With R5 the job would stop in the middle | 05 |
| R10 | Settings | JSON file in the user's application data folder, separate from the original's. The application writes it; nobody has to edit it. | The original's format was removed from .NET. JSON support is part of .NET. | 06 |
| R11 | Laser-on framing | `M4` at 3%, as an ordinary job | `M4` switches off at standstill, and Pause and Stop work | 06 |
| R12 | SVG import | New reader that follows the SVG standard | 12 errors of the original confirmed by running it, among them burning hidden layers | 08 |
| R13 | macOS signature | Ad-hoc signature, no Apple notarization at first | Notarization needs a paid Apple account | v0.1 |
| R14 | Controllers that are not GRBL 1.1 | Three states: supported, unsupported, unknown. Only the first can move or run a job. **Versions above 1.1 are unsupported,** and the others get no status queries. | The earlier plan refused jobs and movement too, but did not say what a newer version or the console may do. The original accepts 1.1 and above. | 04 |
| R15 | A command without an answer | It keeps its place. After its timeout no new line is sent until the answer, a reset or a new connection. | GRBL's answers have no number. Otherwise every later answer could belong to the wrong line. | 04 |
| R16 | Power limits | Refuse a job if `$30` or `$31` is unknown, or `$30` is not greater than `$31`. Percentages take `$31` into account. | GRBL then gives full power, even for `S0` (run) | 05 |
| R17 | Origin after a stop | Extends R6: also select the coordinate system of the start again. **Always restore the origin, also if the position is doubtful, and then show a warning. Provisional: see open question 3.** | A reset goes back to `G54` (run). The project owner chose convenience over the recommendation, which was to restore nothing if the position is doubtful. | 05 |

R5 to R9, R11 and R14 to R17 differ from the original on purpose. They are the changes to controller behavior that `AGENTS.md`
requires approval for. They all have it.

## Target machine

Genmitsu Cubiko with the 5.5 W laser attachment, stated by the project owner on 2026-12-31. It is a CNC mill that can carry a laser. None of
the following was verified on the machine.

| Subject | Reported by the manufacturer | Meaning for the plans |
|---|---|---|
| Firmware | GRBL 1.1h, 32 bit, with the manufacturer's own versions (latest V45.2) | `$I` and the greeting may differ from standard GRBL. Get the real text before the hardware test. |
| Connection | USB with a CH340 chip, 115200 baud | The default baud rate fits |
| Highest speed | 2000 mm/min | The sample file runs at exactly this speed |
| Spindle | 10,000 rpm | **`$30` may be 10000 and not 1000.** Then `S500` is 5% power, not 50%. Read `$30` and `$31` before running the sample; the calculation is in the v0.1 plan. |
| Laser mode | For its 5.5 W kits: `$32=1` with the laser, `$32=0` with the spindle | `$32=0` is likely when the laser has just been fitted, so R7 matters here |
| Mode on the machine | "CNC Mode" must be selected before using the laser | First step of the hardware test |
| Z axis | It has one, unlike most lasers | Supports R8: no Z move at the end of a job |
| Limit switches and housing sensor | Present | Alarms and the `Door` state can occur in normal use |

Sources, read on 2026-12-31: <https://docs.sainsmart.com/article/8f6ypseduj-cubiko>; the instruction manual
<https://genmitsu.s3.us-east-1.amazonaws.com/101-60-CUBK/Cubiko_Instruction_EN_DE_JP_250427.pdf>, through a search summary only; and
search summaries of the manuals of the 5.5 W laser kits for other Genmitsu machines.

## Open questions for the project owner

**1.** The greeting of the controller and its text for `$I` and `$$`. Phase 04 was built without it; it is needed to finish it, and before the
hardware test. Reading it is an action on hardware, so only the project owner does
it. It also settles `$13`, `$30`, `$31`, `$32`, the travel (`$130` to `$132`) and homing (`$22`). Was the laser fitted
when it was read?

**2.** R12 and R13: confirm or change, each before the phase named in the table.

**3. Revisit R17.** The origin is restored after a stop even if the position is doubtful, for example after a reset during a movement. If the motors
lost steps, the next job burns in the wrong place. Decide again with the result of the hardware test in v0.1, step 3: if the position is
wrong after a Reset during a movement, go back to restoring nothing in that case.

The repository is public (stated by the project owner), so automatic tests on GitHub do not use paid minutes.

## Postponed features

Not planned before 09 is complete. This list exists so that nothing disappears silently.

| Feature of the original | Reason |
|---|---|
| WiFi, Telnet and WebSocket connections, WiFi setup | USB first. The connection type in 04 allows adding it. |
| Marlin, Smoothieware and VigoWork controllers | Outside the objective of v0.1 |
| Vendor functions for Ortur, Longer and Aufero; firmware flashing; CH340 driver installer | Specific to Windows or to one vendor |
| 3D (OpenGL) preview, live color of executed lines | The 2D view covers the need |
| Centerline tracing | Needs a macOS and Linux build of AutoTrace; the original ships a Windows program |
| Translations | Text is kept in one place so that they can be added |
| Material database, usage statistics, laser-life counter, Telegram, sounds | Not needed to run a job |
| Auto-cooling, repeating a job, several passes, multi-machine start | After job control has proved itself |
| Hotkeys, color schemes, project files (`.lps`) | `.lps` uses the removed storage format |
| Reading settings and buttons of the Windows version | Same reason |

## Non-goals

Firmware changes, cloud or mobile control, redesign without need, and any automatic operation of physical hardware.

## Phase gates

| Gate | Needed to pass |
|---|---|
| Every phase | Its acceptance criteria are met or reported as not met; the solution builds with 0 warnings; all tests pass; `LaserGRBL/` is unchanged; documents are updated |
| 03 | The project owner has opened the application and confirmed what it shows |
| 04, 05 | Tests pass against recorded answers and against the simulated GRBL on macOS. On Linux too, in the workflow. |
| 06 | The whole operation works against the simulated GRBL. No real port has been opened. |
| v0.1 | The project owner has approved and carried out the hardware procedure |

Automated work never opens a real port. Only the hardware procedure in the v0.1 plan does, and a person carries it out.
