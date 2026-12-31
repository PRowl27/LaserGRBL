# Phase 02C — Parser corrections and automatic tests

**Status:** complete, 2026-12-31, except that the workflow has not run yet. See [Results](#results). **Needs:** 02B.

## Objective

The port reads G-code as GRBL 1.1h does. Defects D1–D3 and D5–D12 of
[02b-gcode-parsing.md](02b-gcode-parsing.md#known-defects) are fixed, lines that GRBL refuses are reported, and tests run
automatically on macOS, Linux and Windows.

**Out of scope:** user interface, connection, sending, G-code generation, resume.

## Decisions

- **GRBL is the reference now, not the original.** Fixtures without a defect must still match the original's recordings.
- **A refused line changes nothing.** GRBL drops the whole line, so the parser state must not change either (run).
- **Upstream names stay.** `G` and `M` keep returning the first such word. New members are added beside them.
- **Units are converted when state is updated,** not when words are read. `Element` keeps the number in the file.
- **What cannot be known is reported, not guessed.** `G28`, `G30`, `G53`, `G54`–`G59` and `G10 L2` depend on values stored
  in the controller.

## GRBL's behavior

All results are from running GRBL 1.1h in simulation, with each line starting at X0 Y0.

| Input | Answer | Position after |
|---|---|---|
| `G90 G0 X50 Y50`, `G1 X60 F6000` | ok, ok | X60 Y50 |
| `G20`, `G0 X1` | ok, ok | X25.4 |
| `G0 Y10`, `G2 X10 Y0 R10 F6000` | ok, ok | X10 Y0, quarter circle |
| `G1 F6000 (speed; fast) X10` | ok | X10 |
| `G0 X10 Y10`, `G10 L20 P1 X0 Y0` | ok, ok | machine stays at X10 Y10; work position X0 Y0 |
| `G0 X10`, `G92 X0`, `G92.1`, `G1 X5 F6000` | all ok | X5 |
| `G0 X1 M8 M3`, `/G0 X1`, `N10 G0 X1`, `T1`, `G93` | ok | as written |
| `G1 F6000 Y1 X`, `… X--5` | error:2 | unchanged |
| `G1 F6000 X1 X2` | error:25 | unchanged |
| `… X1,5`, `… X5-`, `… X10*71`, `%` | error:1 | unchanged |
| `G1 X10` without any `F` before | error:22 | unchanged |
| `M6`, `G41`, `G5 X1`, `G1 X5 E1 F600` | error:20 | unchanged |
| `G0 X1 G1` | error:24 | unchanged |
| `G2 X10 F600` | error:35 | unchanged |
| `G1 X5 S-1 F600` | error:4 | unchanged |

`%` alone is common in files. It is refused but harmless, so it is marked and never sent (Phase 05), not reported.

## Design

All in `lasergrbl-native/src/Core/GCode/`.

### Reading a line (`GrblCommand.BuildHelper`)

1. Remove comments: `(` starts one and `)` ends it; `;` outside parentheses ends the line; a `;` inside parentheses means
   nothing. Keep the rest of the text handling (upper case, single spaces, tabs) as it is. This fixes D5.
2. Skip characters `<= ' '` and `/`.
3. Read pairs of letter and number. A number is an optional `+` or `-`, then digits with at most one `.`, with at least one
   digit. `X.5`, `X5.` and `X+5` are valid. Not a letter where one is expected: error 1. No number: error 2.
4. Collect all `G` words in one list and all `M` words in another. Any other letter twice: error 25.
5. Do not use exceptions for control flow. Remove the empty `catch`.

New members:

```csharp
public bool HasG(decimal number);          // any G word on the line
public bool HasM(decimal number);
public int? Error { get; }                 // GRBL's error number, null if the line is accepted
public bool IsProgramMarker { get; }       // the line is only "%"
```

Rewrite `IsPause`, `IsAbsoluteCoord`, `IsRelativeCoord`, `IsM3`, `IsM4`, `IsM5`, `IsSetWCO`, `IsCW` with them.
`DeleteHelper` must also release the lists. `Error` stays after it.

### Checking a line (new file `GrblCheck.cs`)

`static int? Check(GrblCommand cmd, StatePositionBuilder state)` returns the first GRBL error that applies and knows the
modal state before the line. Implement the rules of `gc_execute_line` in GRBL's `gcode.c` that apply here:

- **Supported `G`:** 0, 1, 2, 3, 4, 10 (`L2`, `L20`), 17–19, 20, 21, 28, 28.1, 30, 30.1, 38.2–38.5, 40, 43.1, 49, 53, 54–59,
  61, 80, 90, 91, 91.1, 92, 92.1, 93, 94. **Supported `M`:** 0–5, 8, 9, 30.
- **Error 20:** any other whole number, `M7` (a build option of GRBL), `G90.1`, `G10` with another `L`, and the letters A, B, C,
  D, E, H, Q, U, V and W. **Error 23:** a fraction that GRBL does not know at all, such as `G1.5`, `G59.1` or `M3.5`.
- **21:** two words of one modal group. **24:** two commands that both need axis words, such as `G92 G0 X1` or `G0 G1 X1`.
- **4:** negative F, N, P, T or S.
- **22, no feed rate:** in mode 1, 2 or 3, a line that has axis words or names `G1`, `G2` or `G3`, while F is 0. So `G1` alone
  is refused, and `G1 F600` alone is accepted. In `G93`, every such line needs its own F. Changing between `G93` and `G94`
  clears F. In `G93`, F is 1 / minutes and never converted from inches.
- **28:** `G4` without `P`; `G10` without `P` and `L`. With only one of them, a missing `P` means the active system, and a
  missing `L` gives 20. **29:** `G10` with `P` above 6. **26:** `G10` or `G92` without axis words.
- **30:** `G53` without `G0` or `G1` active. **31:** axis words while `G80` is active, also
  with `G92` or `G49`. **37:** `G43.1` with an axis other than Z.
- **Arcs:** 26 without axis words; 32 without an axis of the plane; 35 without `R`, `I` or `J`; 34 if the radius is too small;
  33 if `R` is used with the same start and end, or if start and end radius differ by more than 0.005 mm **and** by more
  than 0.5 mm or 0.1%. A full circle with `I` and `J` is valid.
- **36:** a word that nothing uses, such as `G0 X1 P3`.
- **11:** more than 79 characters after removing spaces and comments. 79 are accepted.

`G38.2` to `G38.5` need axis words (26) and a feed rate (22) too. These rules were run on 2026-12-31.

`$` lines are not checked. Do not add rules by guessing: step 2 records the expected result for every rule.

### State (`StatePositionBuilder.AnalyzeCommand`)

Order: clear `LastArcHelperResult`; if the line has an error, return zero time; update modals with **every** `G` and `M`
word (D1); update units (D2); update offsets; update position; update F and S.

- **Units:** with `G20`, multiply X, Y, Z, I, J, R and F by 25.4. Never S or P. Add `UnitsMode` to `UpdateModalsNB` and to
  `GetSettledModals`.
- **Offsets:** keep two per axis, one for `G92` and one for the coordinate system. `G92` sets the first. `G92.1` clears it
  (D8), after the move: `G92.1 X5` also moves, and its target still uses the old offset. `G10 L20 P0` or `P` of the active system sets the second so that the current position gets the given value (D7).
  No `G10` line is a move. `G43.1` shifts Z, and `G49` ends that.
- **`M2` and `M30`** reset the state to G1, G17, G90, G94, G54, M5 and M9, but not the units, F or S (source: `gcode.c`).
- **Unknown positions:** `G28`, `G30`, `G53`, a change to `G55`–`G59`, `G10 L2` and `G10` for another system leave the position
  as it is and set `PositionIsUncertain`. So do `G38.2` to `G38.5`, where the end depends on a probe, and arcs in
  `G18` or `G19`, which the original treats as arcs in X and Y.

### Arcs (`G2G3Helper`)

- **`R` form (D3),** with `dx`, `dy` from start to end and `r` the value of `R`:
  `h = 4*r*r - dx*dx - dy*dy`; negative means error 34. `h = -sqrt(h) / sqrt(dx*dx + dy*dy)`; negate `h` for `G3`; if
  `r < 0`, negate both `h` and `r`. If `dx` and `dy` are both 0, because only Z moves, the arc has no length. Then `I = 0.5*(dx - dy*h)`, `J = 0.5*(dy + dx*h)`.
- **Bounds (D11):** replace `BBBox`. Start with both end points. For each of the angles 0, 90, 180 and 270 degrees that lies
  inside the sweep, add that extreme point of the circle. A full circle adds all four. Keep `Round14` for the end points.

### Ranges (`GrblFile.Analyze`)

- While the laser burns, count the position before the line and the position after it (D12), or the arc's bounds (D6).
- A line without a move, with the laser on, still counts its position.
- `G0` under `M3` still counts as drawn, as in the original: with laser mode off the laser really is on.
- `LoadFile` and `Load` keep their parameters. Add `CancellationToken cancel = default` at the end and check it every 1,000
  lines, because the viewer cancels loads.
- New: `IReadOnlyList<GCodeProblem> Problems`, with `record GCodeProblem(int LineNumber, string Text, int ErrorCode)`, and
  `bool PositionIsUncertain`. `LineNumber` counts lines in the file, starting at 1, including blank ones.

## Steps

1. **Simulated GRBL.** Add `lasergrbl-native/tests/SimulatedGrbl/build.sh`. It fetches the two pinned commits into
   `tests/SimulatedGrbl/bin/` (`bin/` is ignored by Git), applies the patch and builds. The recipe below was run from clean
   copies on macOS. *Check: it prints the version line `[VER:1.1h.20190830:]`.*

   | | |
   |---|---|
   | Firmware | `https://github.com/gnea/grbl`, commit `bfb67f0c7963fe3ce4aaf8a97f9009ea5a8db36e` |
   | Simulator | `https://github.com/grbl/grbl-sim`, commit `9bdd1654c7eb6cacf03e35340b38c962bcebe013`, cloned into the firmware's `grbl/grbl-sim` |
   | Patch | [attachments/grbl-sim-fixes.patch](attachments/grbl-sim-fixes.patch), with `git apply`, in `grbl/grbl-sim` |
   | Build | `make PLATFORM=LINUX LINUX_LIBRARIES=-pthread FLAGS="-g -O2 -fcommon -Wno-everything" new`, on macOS too |
   | Result | `grbl_sim.exe` and `gvalidate.exe`. They are normal macOS or Linux programs despite the names. |

   `-Wno-everything` is a clang option. For gcc on Linux use `-w` instead (not tried). Both projects are GPLv3. Nothing of
   them is shipped or committed except the patch.
2. **Record what GRBL accepts.** Add `check-cases.txt`, one short program per line with `|` between G-code lines: every row
   of the table above, and at least one accepted and one refused case per rule in *Checking a line*. A script
   `record-check.sh` runs each through `gvalidate.exe` and writes `check-cases.expected.txt`. `gvalidate` stops at the first
   refused line and **exits with GRBL's error number**, or 0.
   **It never ends on a valid arc or on `M0`** (run). It does not load the settings, so the arc tolerance is 0 and the arc
   gets endless segments. So put a valid arc only on the last line of a case: later lines would not be checked. Give each case
   its own process and folder, 3 s, and no input. Record a timeout as "accepted" only for these two; for any other line it
   is a failure of the script. Run the cases in parallel, 6 at a time. *Check: the table's rows give the results shown
   above.*
3. **Rewrite `BuildHelper`,** then the word checks. *Check: fixtures without a defect still match.*
4. **Add `GrblCheck`.** *Check: a theory test over `check-cases.expected.txt` passes. If GRBL's result differs from a rule in
   this plan, GRBL is right: change the rule and say so in the report.*
5. **Fix the state** (D1, D2, D7, D8), then **arcs** (D3, D11), then **ranges** (D6, D12). One commit-sized change each.
   *Check after each: the matching test in the next section.*
6. **Update the tests.** Rename `KnownDefectTests` to `GrblBehaviorTests` and change each assertion to the value below.
   Remove the `D*` cases from the comparison with the original, except D4, and delete their `.expected.txt` files. Keep the
   `.nc` files as input. In `ParserReport.cs`, mark any other fixture that changes because of a fix, with the defect number.
7. **Automatic tests.** Add `.github/workflows/tests.yml` as below. *Check: `dotnet build` and `dotnet test` with the same
   options pass locally. The workflow itself can only be checked after a push, which needs approval.*
8. **Comments in the code:** `GrblCommand.cs`, `StateBuilder.cs`, `MathHelper.cs` and `GrblFile.cs` name old phase numbers.
   Change them: controller responses are now 04, preview 03, raster 07, SVG 08.
9. **Documents:** `02b` (note that the defects are fixed), `MIGRATION.md`, `RISKS.md`, `building.md`, `strategy.md`.

## Expected test results

| Defect | Input | New result |
|---|---|---|
| D1 | `G90 G0 X50 Y50`, `G1 X60 F1000` | X60 Y50 |
| D2 | `G20`, `G0 X1` | X25.4 Y0 |
| D3 | `G0 Y10`, `G2 X10 Y0 R10 F600` | moving range X 0 to 10 |
| D5 | `G1 (speed; fast) X10` | sends `G1X10\n` |
| D6 | the existing test | drawing range X 10 to 12 |
| D7 | `G0 X10 Y10`, `G10 L20 P1 X0 Y0` | X10 Y10; a following `G0 X5` gives X15 |
| D8 | the existing test | X5 Y0 |
| D9, D10 | the existing tests | X0 Y0, after refusal with error 2, 2, 1, 25 and 1, 1, 1 (add `F600` to the lines) |
| D11 | the three existing arcs | sizes 10, 11.2, 11.2 |
| D12 | both existing tests | drawing range X 10 to 60 |

Also: `sailfish_point.nc` has 0 problems, 3,060 commands and still ranges over X −10.8 to 10.8 and Y −14.9 to 10.7. If the
last three commands or the ranges change, explain why before accepting it.

## Workflow file

```yaml
name: Tests
on:
  push:
    branches: [port-to-native]
  pull_request:
permissions:
  contents: read
jobs:
  test:
    strategy:
      fail-fast: false
      matrix:
        os: [macos-latest, ubuntu-latest, windows-latest]
    runs-on: ${{ matrix.os }}
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: 11.0.x
      - run: dotnet build lasergrbl-native/lasergrbl-native.slnx -warnaserror
      - run: dotnet test lasergrbl-native/lasergrbl-native.slnx --no-build
```

The action versions were the newest on 2026-12-31. The original's project is not built here: it needs Mono.

## Acceptance criteria

- [x] Every row in both tables has a passing test.
- [x] `GrblCheck` agrees with GRBL on every recorded case.
- [x] Fixtures without a listed defect still match the original, in all three test languages.
- [x] A file with 1 million lines loads in under 3 s on the development Mac (02B: 0.9 s).
- [x] The workflow file is present. Its first run is reported as passed, failed or not run. **Not run:** it needs a push.

## Results

On macOS ARM64: the build has 0 warnings, and 406 tests passed. Linux and Windows were not tested.

| Check | Result |
|---|---|
| 245 recorded programs, `GrblCheck` compared with GRBL | Same first error in all |
| Random programs compared line by line with GRBL's own code: error, position, offsets, F and S | 2.7 million lines with 680,000 arcs, all the same except 2 arcs; see below |
| Cases compared with the original | Same results in all three languages |
| File with 1 million lines | Loads in 0.6 to 0.95 s |
| `sailfish_point.nc` | 0 problems, 3,060 commands, ranges unchanged |

The random comparison was done once and is not in the repository. It used GRBL's parser without motion, after changing
the validator to print GRBL's state after every line. It found five errors that the tests had missed. All are fixed and have a test:

- `G92.1` with axis words moved to the wrong target.
- `G10 L20` on the same line as `G55` changed the offset of `G54`.
- An empty line in `G93` cleared F.
- `G43.1` was ignored.
- **A single line could stop a file from loading:** an `R` arc that moves only Z, or a time too long to count.

**Known difference:** if the ends of an `R` arc are exactly 2 × R apart, rounding in GRBL decides whether it answers
error 34. The port accepts the arc. GRBL then stops the job itself.

### Differences from the plan

- GRBL differed from this plan in four rules. They are corrected above: 28, 31, F in `G93`, and `G92.1` with a move.
- Seven fixtures "without a defect" contained lines that GRBL refuses, such as moves without a feed rate. They now contain
  only accepted lines, and the original's results were recorded again. A test checks this.
- **The simulator garbled about 1 line in 1,000,** because its two threads shared the serial buffers without a lock. This gave
  wrong `error:1` answers. The patch now fixes it: 0 wrong answers in 28,903 lines, before 87 in 115,968.
- Numbers of 10¹² and more are refused with error 2, which GRBL does not do. Positions calculated from them could overflow.

## Traps

- `[InlineData(0.1)]` for a `decimal` parameter gives a wrong number on .NET 11. Use strings.
- macOS refuses to start a program whose file was overwritten in place. Delete it, then copy.
- The simulator's first start answers `error:7`, because its memory file is empty. It is harmless. Give every run its own
  empty folder, because the program keeps settings in `EEPROM.DAT` there.
