# Architecture overview

**Status:** updated 2027-01-02 with Phase 06A. Evidence is in `docs/planning/PORTING_AUDIT.md`.

## Current architecture

The original application is a single WinForms project on .NET Framework 4.0. The native port is a separate
solution, `lasergrbl-native/lasergrbl-native.slnx`. Its `Core` project contains the G-code parser and file analysis,
migrated from the original in Phase 02B. Since Phase 02C it reads G-code as GRBL 1.1h does. `Desktop` is a viewer for G-code files (Phase 03). `Protocol`
connects to a GRBL controller over any stream (Phase 04) and runs jobs (Phase 05). `Serial` opens serial ports (Phase 06A). No window uses these two yet. `Imaging` is still empty.

The original:

```
LaserGRBL/
├── GrblCommand.cs        G-code line tokenizer; also UI colors and response status
├── StateBuilder.cs       Modal state, position, arcs and time estimates
├── GrblFile.cs           File loading and analysis; also drawing and image conversion
├── Core/                 GrblCore (GRBL protocol, streaming, UI calls) and its
│                         Marlin, Smoothie and Vigo subclasses
├── ComWrapper/
│   ├── RJCP/             SerialPortStream; needs libnserial on macOS and Linux
│   ├── MySerial/         Fork of Mono's SerialPort; needs Mono on macOS and Linux
│   ├── WebSocket/        WebSocketSharp source
│   └── Emulator.cs       Connects the application to the emulator
├── GrblEmulator/         In-process simulation of part of GRBL 1.1
├── Tools/                Settings, timers, JSON, Windows helpers
├── SharpGL/              OpenGL preview; Windows only
├── RasterConverter/      Image to G-code
├── CsPotrace/            Vectorization; managed C# port of potrace
├── Clipper/              Polygon clipping; managed C#
├── Autotrace/            Centerline tracing through autotrace.exe; Windows only
├── Hershey/              Vector font for generated text
├── SvgLibrary/, SvgConverter/   SVG import
└── Generator/            Cutting, power/speed and shake test forms
```

**Key structural fact:** `GrblCore` is not a portable core. Its constructor takes three WinForms objects, and it
opens dialogs directly. The G-code parser, by contrast, is mostly free of UI code and was migrated first.

### Migrated code in `lasergrbl-native/src/Core/GCode/`

| Type | Purpose |
|---|---|
| `GrblCommand` | One line of G-code: its words, and the text to send |
| `GrblCommand.StatePositionBuilder` | Modal state, position, arcs and time, updated command by command |
| `GrblCheck` | GRBL's rules for a line: the error number it would answer. New, not from the original. |
| `GrblFile` | A program: its commands, total time, ranges and problems |
| `GCodeProblem` | A line that GRBL refuses, with its line number and error |
| `ProgramRange` | The areas moved over and drawn, and the power range |
| `Toolpath` | The path as straight pieces, for drawing. New, not from the original. |

Type and member names, and the layout of the files, match the original so that upstream changes stay easy to compare.
Values that the original reads from application settings are parameters here.

### New code in `lasergrbl-native/src/Protocol/`

| Type | Purpose |
|---|---|
| `GrblResponseParser`, `GrblResponse` | One line from GRBL, as a type |
| `ControllerState`, `GrblSettings` | What is known about the controller, always in mm |
| `GrblCompatibility` | Whether a controller may move and run jobs |
| `GrblLine` | The rules for a line that is sent |
| `GrblConnection` | Connecting, sending, matching the answers, status queries |
| `GrblTexts` | The meaning of error, alarm and setting numbers |
| `JobCheck`, `JobIssue` | What blocks a job, and what the user should know before it |
| `JobRunner`, `JobProgress` | Sends a file, pauses, resumes, stops, and restores the origin. The only class that sends a file. |
| `MachineActions` | Everything the user can do with the machine, and the one condition for each action |
| `PowerScale` | What GRBL makes of an `S` value, with `$30` and `$31` |

None of it is from the original, except the tables in `CSV/`. In the original, `GrblCore` does all of this together with the user interface.

### Other new code of Phase 06A

| Type | Purpose |
|---|---|
| `SerialPorts` in `Serial` | Lists the ports, and opens one as a stream with `System.IO.Ports` |
| `AppSettings`, `SettingsFile` in `Desktop` | What the application remembers, as a JSON file |
| `TrafficLog` in `Desktop` | Writes what is sent and received to a file |
| `KeepAwake` in `Desktop` | Keeps the computer awake during a job |

## Upstream tracking

| Remote or branch | Repository | Role |
|---|---|---|
| `upstream` | `arkypita/LaserGRBL` | Original project. Baseline commit `1f9337b`. |
| `origin` | `PRowl27/LaserGRBL` | This fork |
| `port-to-native` | local and `origin` | Migration work |

No submodule is used. `LaserGRBL/` in this repository is identical to the baseline and stays unmodified.

## Proposed dependency direction

```text
Desktop (Avalonia)
    |
    +--> Protocol     GRBL responses, controller state, job control
    |        |
    |        +--> Core      G-code parsing and analysis, toolpath
    |
    +--> Serial       Opens a port and returns it as a Stream
    |
    +--> Imaging      Raster and vector conversion to G-code
             |
             +--> Core
```

- `Protocol` works on a `System.IO.Stream` and does not know `Serial`. So the simulated GRBL and test doubles can take the
  place of a port.
- The UI must not own protocol state or serial transport details.
- `Core` depends on no other project in the solution, and on no UI framework.
- G-code parsing belongs in `Core` because the protocol, imaging, preview and emulator all need it. Earlier
  versions of this document listed it under both `Core` and `Protocol`.

Do not add modules before evidence supports them.

## Target framework

**Decision:** `net11.0`, accepted by the project owner on 2026-12-30.

| Target | Support ends | Notes |
|---|---|---|
| `net11.0` (STS) | 2028-11-14 | Installed. Phase 02A builds and tests run on it. |
| `net10.0` (LTS) | 2028-11-14 | Not installed. Still rounds `(decimal)double` to 15 digits, as the original does, according to Microsoft. Not tested here. |
| `net9.0`, `net8.0` | 2026-11-10 | Out of support. Not candidates. |

Dates are from <https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core>, checked 2026-12-30.

**Why `net11.0`:** it is supported for as long as `net10.0` and needs nothing new installed. Its numeric
differences from .NET Framework (see `PORTING_AUDIT.md` §12) make exact comparison harder, but `net10.0` is
expected to share four of the six, so the tests need tolerances either way. Phase 02B uses nothing specific to
either version, so changing the target later means editing one line per project.

## UI framework

**Decision:** Avalonia 12.2.2 with SkiaSharp for drawing, and no MVVM package: R1 to R3 in `docs/planning/ROADMAP.md`. It builds on macOS ARM64, and a window without a
screen worked in a test. The project owner confirmed the application on macOS.

## Open questions

Recommendations and their reasons are in the table in `docs/planning/ROADMAP.md`:

- **SVG reader:** R12, before Phase 08.
