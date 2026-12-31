# Risk register

**Status:** updated 2026-12-30, after Phase 02B. Evidence for each finding is in `PORTING_AUDIT.md` at the
section shown.

Mitigations are proposals, not accepted decisions. Do not install or upgrade anything only because it is named
here. The first usable milestone loads existing G-code files, so raster conversion, vector tracing and advanced
preview rendering stay off the critical path.

## Confirmed

| Risk | Evidence | Proposed mitigation | Needed by |
|---|---|---|---|
| **The parser misreads some valid G-code, and its results move the machine.** Framing buttons use the parsed range, and resume-from-line moves to the parsed position. Defects D1, D2, D11 and D12 can make the frame smaller than the area that the laser burns. D5 drops moves from the text that is sent. | `phases/02b-gcode-parsing.md` | The port behaves like the original, with a test for each known defect. Only D4 is fixed. Fix the others only as approved, separate changes. | The fixes must be decided before 05 |
| **Numbers differ between .NET Framework and .NET 11** | §12 | Compare against the original with defined tolerances, as Phase 02B does. | Every phase that generates G-code |
| **Only one real G-code sample** | `sample_gcode/sailfish_point.nc`, a raster job | Phase 02B covers the rest with synthetic fixtures. Add a real vector job with arcs when one is available. | 05 |
| **The emulator does not run outside Windows and covers only part of GRBL 1.1** | §5 | Replace its Windows dependencies in 02D. Do not treat a passing emulator test as proof of error handling. | 02D |
| **No USB serial implementation works on macOS** | §4 | Choose between `System.IO.Ports` and `SerialPortStream` with `libnserial`. | 04 |
| **`BinaryFormatter` was removed from .NET** | §3 | Choose a new format for settings and projects. | First phase that saves anything |
| **`GrblCore` is coupled to the UI** | §3 | Extract protocol logic in small steps. | 02C, 02D |
| **WinForms has no macOS or Linux implementation** | §11 | Rebuild the UI on Avalonia (candidate). | 03 |
| **GDI+ is Windows only** | §3 | Choose a rendering and imaging library when requirements are known. | 05, 06 |
| **Win32 and registry code** | §3 | Keep it out of the shared projects. | Ongoing |

## Open

| Risk | Proposed mitigation |
|---|---|
| **Physical machine safety** | Hardware isolation and human-gated validation, as set out in `AGENTS.md`. |
| **Upstream divergence** | Leave `LaserGRBL/` unchanged. Check it with the command in `PORTING_AUDIT.md` §1. |
| **Unverified platforms** | Linux and Windows builds have not been tried. Report them as untested until they have. |
| **Dependency and licensing** | Check that a package exists, who publishes it and its license before proposing it. Three packages named in earlier documents did not exist (§4). |
| **Loss of user work** | Check Git status first, use focused branches, and get approval for destructive actions. |

## Closed

| Risk | Outcome |
|---|---|
| **Upstream source cannot be built on macOS** | It compiles with Mono's reference assemblies; see `docs/development/building.md`. |
| **Upstream baseline not confirmed** | Confirmed: `1f9337b`, and the source here is identical to it. |
| **`Microsoft.VisualBasic` references** | Harmless. The namespace exists on .NET 11. |
| **Clipper is a native binary** | It is managed C# source. |
