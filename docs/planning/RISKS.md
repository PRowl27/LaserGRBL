# Risk register

**Status:** updated 2027-01-01, with the revised plans for 04, 05 and v0.1. Evidence for each finding is in `PORTING_AUDIT.md` at the
section shown.

Mitigations are proposals, not accepted decisions. Do not install or upgrade anything only because it is named
here. The first usable milestone loads existing G-code files, so raster conversion, vector tracing and advanced
preview rendering stay off the critical path.

## Confirmed

| Risk | Evidence | Proposed mitigation | Needed by |
|---|---|---|---|
| **The parser misreads some valid G-code, and its results move the machine.** Framing buttons use the parsed range, and resume-from-line moves to the parsed position. Defects D1, D2, D11 and D12 can make the frame smaller than the area that the laser burns. D5 drops moves from the text that is sent. | `phases/02b-gcode-parsing.md` | Fixed in Phase 02C and compared with GRBL itself. **What remains:** after `G28`, `G53`, `G55` and similar, the position depends on values in the controller. `GrblFile.PositionIsUncertain` reports this, and framing and resume must respect it. | 05, 06 |
| **Numbers differ between .NET Framework and .NET 11** | §12 | Compare against the original with defined tolerances, as Phase 02B does. | Every phase that generates G-code |
| **Only one real G-code sample** | `sample_gcode/sailfish_point.nc`, a raster job | Phase 02B covers the rest with synthetic fixtures. Add a real vector job with arcs when one is available. | v0.1 |
| **Laser stays on during a pause when `$32=0`**, GRBL's default | Simulated GRBL, 3 of 3 runs | Refuse to start a job unless `$32=1` (R7). | 05 |
| **Buffered moves cannot be recalled.** After a stop or a lost cable, up to 127 bytes and 15 moves may still run. | GRBL source and simulation | Stop with pause and reset, never with a queued command (R6). Tell the user after a lost connection. | 05, v0.1 |
| **Every reset clears the origin set with `G92`** | Simulated GRBL, 6 of 6 runs | Restore it after a stop, and say so when that is not possible. | 05 |
| **The simulated GRBL is not hardware** | It never loses bytes and has no USB, motors or switches | Tests check the buffer limit themselves. Hardware test in stages, by the project owner. | 04, v0.1 |
| **The simulator needs a patch and two outside repositories** | `phases/attachments/grbl-sim-fixes.patch` | Pinned commits. If they disappear, keep own copies. GRBL's answers for the parser tests are recorded, so those need neither. | 04 |
| **A cancelled or late command could shift all later answers** | GRBL's answers have no number. Source and simulation. | The command keeps its place; nothing new is sent while one is overdue (R15). | 04 |
| **Wrong power limits give full power.** With `$30` not greater than `$31`, GRBL uses full power for every `S`, also `S0` and at standstill. | Simulated GRBL and `spindle_control.c` | Refuse the job (R16). Check by hand before the hardware test. | 05, v0.1 |
| **A reset changes the active coordinate system to `G54`** | Simulated GRBL | Select it again after a stop (R17). | 05 |
| **The origin is restored although the position may be wrong.** If the motors lost steps in a reset during a movement, the next job burns in the wrong place or hits a clamp. | Choice of the project owner (R17), provisional | Warning that stays until the origin is set or the machine is homed, and again before the next job. Revisit after the hardware test. | 05, 06, v0.1 |
| **No USB serial implementation works on macOS** | §4 | `System.IO.Ports` (R4), in use since 06A. Tested with virtual terminals only. | 06 |
| **`BinaryFormatter` was removed from .NET** | §3 | JSON for settings (R10). Project files are postponed. | 06 |
| **`GrblCore` is coupled to the UI** | §3 | Write the protocol new, with `GrblCore` as the source of behavior. | 04, 05 |
| **WinForms has no macOS or Linux implementation** | §11 | Rebuild the UI on Avalonia (R1). | 03 |
| **GDI+ is Windows only** | §3 | SkiaSharp (R2). | 03, 07 |
| **Win32 and registry code** | §3 | Keep it out of the shared projects. | Ongoing |

## Open

| Risk | Proposed mitigation |
|---|---|
| **The simulated GRBL could stop building on Linux or macOS,** because it is old code. | It was built on Linux for the first time on 2027-01-01, by the workflow for commit `58b3a7d`, and its tests ran there. The commits of its sources are fixed. |
| **The firmware of the target machine may not be recognized as GRBL 1.1,** because the manufacturer has its own versions. Then it can be connected but not moved. | Get the real greeting and `$I` before the hardware test. The rules are in `GrblCompatibility`. |
| **Physical machine safety** | Hardware isolation and human-gated validation, as set out in `AGENTS.md`. |
| **Upstream divergence** | Leave `LaserGRBL/` unchanged. Check it with the command in `PORTING_AUDIT.md` §1. |
| **Unverified platforms** | The tests of Phase 04 passed on Linux and Windows on GitHub. The application has not been launched there. |
| **macOS blocks the first start of packages without notarization** | Explain it in the user guide (R13). |
| **Dependency and licensing** | Check that a package exists, who publishes it and its license before proposing it. Three packages named in earlier documents did not exist (§4). |
| **Loss of user work** | Check Git status first, use focused branches, and get approval for destructive actions. |

## Closed

| Risk | Outcome |
|---|---|
| **The original's emulator does not run outside Windows** | It is not ported. Simulated GRBL replaces it. |
| **Upstream source cannot be built on macOS** | It compiles with Mono's reference assemblies; see `docs/development/building.md`. |
| **Upstream baseline not confirmed** | Confirmed: `1f9337b`, and the source here is identical to it. |
| **`Microsoft.VisualBasic` references** | Harmless. The namespace exists on .NET 11. |
| **Clipper is a native binary** | It is managed C# source. |
