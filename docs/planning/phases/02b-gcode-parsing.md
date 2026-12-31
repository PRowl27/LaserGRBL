# Phase 02B — G-code parsing and regression tests

**Status:** complete, 2026-12-30. See [Results](#results).

This is the record of a finished phase. It uses the phase numbers of that time. On 2026-12-31 the roadmap got new numbers and the
sample file new values; both are noted below. Phase 02C fixed the
remaining defects on 2026-12-31, see [02c-parser-corrections.md](02c-parser-corrections.md), and renamed the tests for them.

## Objective

Move the original G-code parser, modal state tracking and file analysis into `lasergrbl-native/src/Core`, and
prove with regression tests that they give the same results as the original.

## Decisions

Accepted by the project owner on 2026-12-30.

| Subject | Decision |
|---|---|
| The original's parsing defects (D1–D10 below) | Port them unchanged, each with a test that names it. The exception is D4: fix it in this phase, because it only affects systems with Turkish casing rules. The others must be decided before Phase 05, which streams files to a controller. |
| Target framework | `net11.0`; see `docs/architecture/overview.md`. |
| Migration approach | Incremental; see `docs/architecture/decisions/0001-incremental-port.md`. |
| Time estimates | Accept the more precise .NET 11 values. The original rounds every command to a whole millisecond, which made the total 18% too high in a test of 1000 raster-sized moves. |
| Real G-code samples | `sample_gcode/sailfish_point.nc`, supplied by the project owner. Synthetic fixtures cover the rest. |

D11 and D12 were found during the phase, after these decisions. They are ported unchanged like the others, until the
project owner decides.

## Scope

Upstream source, at baseline `1f9337b`:

| File in `LaserGRBL/` | Lines | Contents |
|---|---|---|
| `GrblCommand.cs` | 99–488 | Line tokenizer, word accessors, text sent to the controller |
| `StateBuilder.cs` | 13–539 | Modal state, position, arcs, time per command |
| `GrblFile.cs` | 135–149 | File reading loop |
| `GrblFile.cs` | 1304–1330 | Command count, total time, quadrant |
| `GrblFile.cs` | 1447–1475 | `Analyze` |
| `GrblFile.cs` | 1682–1824 | `ProgramRange` |
| `Tools/MathHelper.cs` | 16–21 | `LinearDistance` |
| `Core/GrblCore.cs` | 3731–4009 | `GrblConfST`. The parser uses only `MaxRateX` and `IsSetConf`. |

`GrblCommand.cs` and `StateBuilder.cs` compile unmodified on `net11.0` once the dependencies below are stubbed.
This was tried in a throwaway project. Replace these dependencies instead of porting them:

| Dependency | Replacement |
|---|---|
| `Settings` ("Support Hardware PWM") | Constructor parameter, default `true` |
| `GrblCore.Configuration` | Pass the maximum rate in. The original default is 4000 mm/min. |
| `System.Windows.Rect`, `Point` | A small `double`-based struct in `Core` |
| `Object3DDisplayList`, `ColorScheme` | None. They belong to the preview and the command log. |
| `CsvDictionary` | None. Error descriptions belong to Phase 02C. |
| `GrblConf` | None. It only converts an old settings format. |

### Out of scope

- Controller responses: `SetResult`, `Status`, `GetResult`, `GrblMessage`, error tables (02C).
- The emulator (02D), serial, streaming, resume and framing.
- Preview, colors and `GetCurrentAlpha`.
- Generating or saving G-code: raster, SVG and test patterns.
- Hardware of any kind.

## Behavior of the original

From running the original code under Mono and reading its source.

### Preserve

- Lines are trimmed and upper-cased. Blank lines are dropped.
- Comments are removed, and spaces are removed from the text sent. Tabs are kept.
- A line with only a comment stays in the list and is sent as an empty line.
- Lines starting with `$` are not parsed and are sent as they are.
- `%`, line numbers such as `N10` and a leading `/` stay in the text sent. The words after them are still parsed.
- `G01` equals `G1`. `X.5`, `X5.` and `X+5` are valid numbers.
- The moving range always includes X0 Y0.
- The drawing range covers moves with the laser on. `G0` counts under `M3` but not under `M4`.
- The power range includes the 0 that applies before the first `S`. It is not valid when every command has the
  same value.
- A `G1` move with no feed rate takes zero time.
- Time counts only X and Y distance, at constant speed. Z moves and acceleration are ignored.
- Words are parsed on demand and then released (`BuildHelper`, `DeleteHelper`). Keep this, because raster files
  can be very large.

### Known defects

The "GRBL 1.1" column comes from reading `gcode.c`, `protocol.c` and `nuts_bolts.c` in the `gnea/grbl`
repository. On 2026-12-31, running GRBL 1.1h in simulation confirmed the column for
D1, D2, D3, D5, D7, D8, D9 and D10.

| # | Input | Original | GRBL 1.1 | Effect |
|---|---|---|---|---|
| D1 | `G90 G0 X50 Y50`, `M3 S500 M8`, `G53 G0 X10` | Parsing stops at the second `G` or `M`, so the rest of the line is ignored | Applies every word | The move is missing from preview, range and time. Resuming after the first example and `G1 X60` goes to X60 **Y0** instead of Y50. |
| D2 | `G20` | Ignored, so `X1` counts as 1 mm. Not restored on resume. | `X1` is 25.4 mm | Range 25.4 times too small, `G0` times too short |
| D3 | `G2 X10 Y0 R10` from X0 Y10 | Ignores `R` and assumes a half circle: range 0 to 12.07 | Quarter circle: 0 to 10 | Range, time and preview wrong |
| D4 | `g3 x1 y1 i1 j0` in a Turkish locale | Sends `İ1` | Expects `I1` | **Corrupted text is sent** |
| D5 | `G1 (speed; fast) X10` | The `;` inside the comment ends the line, so only `G1` is sent | Moves to X10 | **The move is never sent** |
| D6 | Laser-off arc, then `M3 S100` | Adds the whole arc to the drawing range | Laser was off | Framing area too large |
| D7 | `G10 L20 P1 X0 Y0` | Treated as a move to X0 Y0 | Sets an offset | Later positions wrong |
| D8 | `G92.1` | Ignored, so the `G92` offset stays | Clears the offset | Later positions wrong |
| D9 | `X`, `X--5`, `X1.2.3`, `X1 X2` | Parsing stops silently; earlier words are kept | Rejects the line | The preview shows a job that the machine will refuse |
| D10 | `X1,5`, `X5-`, `X10*71` | Reads 15, -5 and 1071 | Rejects the line | As D9 |
| D11 | `G2 X23 Y34 I-4 J-3` from X24 Y33, almost a full circle | Range of the short arc: 1 × 1 mm | 10 × 10 mm | Range too small. Happens when an arc over 270° ends in the quadrant where it starts, and with some exact 270° arcs because of rounding. |
| D12 | `M4 S100`, `G0 X10`, `G1 X60 F600` | Drawing range X60 to X60 | Draws from X10 to X60 | Range too small. The start of a cut is not counted if the laser was off before it. |

Only D4 and D5 change what is sent to the controller. The others make the application wrong about the job, which
matters because framing and resume move the machine to positions that the parser calculated.

**D1, D2, D11 and D12 can make the frame smaller than the area that the laser burns.** Decide these first.

## Tasks

1. **Record the original's results.** Build the original as described in `docs/development/building.md`. Write a
   small driver that runs fixtures through it and prints words, stored text, sent text, modal state, position,
   ranges and time. Keep the driver in `lasergrbl-native/tests/UpstreamOracle/`, outside the solution, because it
   needs Mono. Commit its output as the expected results.
2. **Create fixtures** in `lasergrbl-native/tests/Core.Tests/Fixtures/`: every case above, a vector job with arcs,
   and files with CRLF, LF, no final newline and a byte order mark. First add
   `lasergrbl-native/tests/.gitattributes` containing `*.nc -text`; otherwise the repository's `* text=auto`
   setting converts CRLF to LF on commit. Use the sample described below as the raster job.
3. **Migrate the code** into `lasergrbl-native/src/Core/GCode/`. Keep the original type and member names so that
   upstream changes stay easy to compare, and keep the copyright and GPL header on every migrated file.
4. **Write the tests**, including one per defect that asserts the approved behavior.
5. **Remove the Phase 02A scaffolding:** `Foundation.cs` and `Class1.cs` in `Core`, and `FoundationTests.cs`.
6. **Update the documents** listed under Deliverables.

### The real sample

**Changed on 2026-12-31** at the project owner's request: 50% power (`S500`), 2000 mm/min and lines 0.1 mm apart. The file now has
a feed rate of its own. Its recording was made again: 3060 commands, 76.386 s, X -10.8 to 10.8, Y -14.9 to 10.7, power 0 to 500.
The extra case with a restored feed rate was removed. The rest of this section describes the file as it was during the phase.

`sample_gcode/sailfish_point.nc` is a raster job with 3060 commands and a mix of CRLF and LF line endings. Do not
normalize it. `sample_gcode/.gitattributes` keeps Git from changing it.

Its only feed rate is in a commented-out line, so the original counts time for the `G0` moves only. Test the file as
supplied, and again with that line restored in memory. Results from the original under Mono:

| | As supplied | With `G0 X-16 Y-16 F3000` restored |
|---|---|---|
| Commands | 3060 | 3060 |
| Time | 3.201 s | 52.575 s |
| Moving range | X -10.8 to 10.8, Y -14.9 to 10.7 | X -16 to 10.8, Y -16 to 10.7 |
| Drawing range | X -10.8 to 10.8, Y -14.9 to 10.7 | Same |
| Power range | 0 to 200 | Same |

### Comparing numbers

- Words, positions and power values: exact.
- Values that pass through `double` (arc ranges and lengths): within 1e-9 mm. .NET 11 no longer rounds these to 15
  digits.
- Time: within 0.5 ms per timed command, because the original rounds each one.
- Mono stands in for .NET Framework. The two may upper-case letters outside ASCII differently, so fixtures use such
  letters only in comments.
- **Do not pass `decimal` test data as `double` literals.** On .NET 11, `[InlineData(0.1)]` with a `decimal`
  parameter gives `0.1000000000000000055511151231`. Use strings or `TheoryData<decimal>`.

## Acceptance criteria

- [x] `dotnet build` and `dotnet test` on the solution succeed on macOS ARM64 with no warnings.
- [x] `Core` has no package references and does not use WinForms, WindowsBase or `System.Drawing.Common`.
- [x] Every fixture matches the original's results within the rules above, except for approved fixes.
- [x] Every defect in the table has a test, and every approved fix is recorded in `docs/planning/MIGRATION.md`.
- [x] The tests also pass with the current culture set to `tr-TR` and to `it-IT`.
- [x] `LaserGRBL/` is still identical to the baseline.
- [x] Linux and Windows are reported as not tested unless the tests were run there. They were not.

## Results

At the end of the phase, 130 tests passed on macOS ARM64. They compared 33 cases with the original in three languages. Within the rules above, the
only difference from the original is the approved fix for D4.

These checks were done once and are not in the repository:

| Check | Result |
|---|---|
| 81,000 random programs with 2.2 million commands, valid and malformed, run through both the original and the port | Same text, words, positions, states and exceptions on every command. Same time, range and quadrant for every valid arc with realistic coordinates. |
| 16,000 random valid programs compared with an independent calculation | The original's times are always right. D6, D11 and D12 explain every wrong range. |
| 149 deliberate mistakes put into the port, one at a time | The tests caught all 148 that change its behavior. |
| Code coverage of `Core` | 98% of lines, 96% of branches |
| Raster file with 1 million lines | Loads in 0.9 s and keeps 102 MB. The original under Mono: 1.3 s and 143 MB. |

The random programs still differ in two cases, both caused by the runtimes and neither by the port:

- **Arcs that GRBL rejects,** because the end point is not on the circle. The last digit can decide between no turn and
  a full turn.
- **Extreme numbers:** arcs at coordinates around 10⁹ mm or with more than 15 digits, and one move that takes 22,000
  years. `double` cannot hold them exactly, and the runtimes round differently.

They also showed that .NET 11 rounds arcs that start exactly at X0 or Y0 differently, which can change the quadrant. The
port now rounds them as the original does.

## Deliverables

- The migrated code, fixtures, expected results, driver and tests.
- Updates to `docs/planning/MIGRATION.md`, `docs/planning/ROADMAP.md`, `docs/planning/RISKS.md`,
  `docs/architecture/overview.md`, `docs/development/building.md` and `docs/testing/strategy.md`.

## Completion report

Report as `AGENTS.md` requires, including any fixture that does not match and why. Stop after this phase. Do not
begin Phase 02C without authorization.
