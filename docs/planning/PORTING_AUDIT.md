# Porting audit — Phase 01 (feasibility)

**Status:** complete. Re-verified 2026-12-30 against the source at upstream commit `1f9337b`, on macOS 27.2
(Apple Silicon) with .NET SDK 11.0.101 and Mono 6.14.1. Sections 1, 2, 5, 8 and 12 were updated after Phase 02B.

**Scope:** `LaserGRBL/`. No hardware connected. No commands sent to physical GRBL.

Findings are verified unless labelled **Assumed** or **Proposed**. **Corrected** marks a finding that
replaces a wrong statement in earlier versions of this file.

## 1. Repository state

| Item | Finding |
|---|---|
| Upstream project | `arkypita/LaserGRBL`, remote `upstream` |
| Upstream baseline | `1f9337b` (2025-05-29): `upstream/master` as last fetched, and the merge base of this branch |
| Fork | `PRowl27/LaserGRBL`, remote `origin` |
| Migration branch | `port-to-native` |
| Original source | `LaserGRBL/`, `LaserGRBL.Tests/` and `LaserGRBL.sln` are identical to the baseline |
| Native port | `lasergrbl-native/` |
| `.cs` files | 751 in `LaserGRBL/`, 1 in `LaserGRBL.Tests/`, 18 in `lasergrbl-native/` |

To check that the original source is still untouched (no output means identical):

```bash
git diff --stat upstream/master -- LaserGRBL LaserGRBL.Tests LaserGRBL.sln
```

**No submodule is used.** The original source is already in the tree, so a remote plus a baseline commit is
enough for comparison. `lasergrbl-native/original/` and `lasergrbl-native/docs/` are empty local directories
that Git does not track, and nothing uses them.

## 2. Projects

| Project | Framework | State |
|---|---|---|
| `LaserGRBL/LaserGRBL.csproj` | .NET Framework 4.0, WinForms | See §6 |
| `LaserGRBL.Tests/LaserGRBL.Tests.csproj` | `netcoreapp3.1`, WinForms | Not in `LaserGRBL.sln`. Cannot build here. |
| `lasergrbl-native/src/Core` | `net11.0` | G-code parser and file analysis, migrated in Phase 02B |
| `lasergrbl-native/src/Protocol`, `Serial`, `Imaging` | `net11.0` | Empty templates |
| `lasergrbl-native/src/Desktop` | `net11.0`, Avalonia 12.2.2 | Template window. Builds; launch not tested. |
| `lasergrbl-native/tests/Core.Tests` | `net11.0`, xUnit 2.9.2 | Comparison with the original, known defects and file loading |

**Corrected:** `LaserGRBL.Tests` is not a placeholder. It has four real test methods for the SVG curve
flattening code (`SvgConverter/BezierToolsTests.cs`), which will be reusable when SVG import is migrated.

`Desktop` does not reference the other native projects yet.

## 3. Dependencies

`LaserGRBL.csproj` uses no NuGet packages. Third-party code is included as source:

| Component | Location | Notes |
|---|---|---|
| Clipper 6.4.2 | `Clipper/Clipper.cs` | **Corrected:** managed C#, not a native C++ binary. No P/Invoke. Boost license. |
| CsPotrace | `CsPotrace/` | **Corrected:** a managed C# port, not a wrapper around the `potrace` program. Its input and one exporter use GDI+ `Bitmap`/`Graphics`. |
| WebSocketSharp | `ComWrapper/WebSocket/` | **Corrected:** it is included in the repository (77 files). |
| RJCP SerialPortStream | `ComWrapper/RJCP/` | See §4 |
| Mono `SerialPort` fork | `ComWrapper/MySerial/` | See §4 |
| SVG library | `SvgLibrary/` | 235 files, 81 of which import `System.Drawing` |
| SharpGL | `SharpGL/` | OpenGL preview, Windows only |
| AutoTrace | `Autotrace/autotrace.exe` | Windows binary, run as a separate process for centerline tracing. **Corrected:** it is unrelated to the Hershey fonts, and `libart` does not replace it. |

### Native imports

**Corrected:** 17 files contain `DllImport`, not 9, and earlier versions named the wrong RJCP files.

| File | Library |
|---|---|
| `Program.cs` | `nvapi.dll`, `nvapi64.dll` |
| `Tools/HiResTimer.cs` | `kernel32.dll` (performance counter) |
| `Tools/OSHelper.cs`, `Tools/WinAPI.cs` | `kernel32.dll`, `user32.dll` |
| `Tools/TaskScheduler.cs` | `ntdll.dll`. **Corrected:** it only sets the Windows timer resolution. It is not the Windows Task Scheduler, so it needs no replacement. |
| `UserControls/FlatComboBox.cs`, `UserControls/ThemeMgr.cs` | `gdi32.dll`, `user32.dll`, `kernel32.dll` |
| `WiFiDiscovery/IPAddressHelper.cs` | `iphlpapi.dll` |
| `SharpGL/` (3 files) | `opengl32.dll`, `glu32.dll`, `gdi32.dll`, `user32.dll`, `kernel32.dll` |
| `ComWrapper/MySerial/` (2 files) | `kernel32`, `MonoPosixHelper` |
| `ComWrapper/RJCP/Native/Windows/` (2 files) | `kernel32.dll`, `cfgmgr32.dll` |
| `ComWrapper/RJCP/Native/Unix/` (2 files) | `libnserial.so.1` |

No file imports `libusb`, `potrace` or `libart`.

### Other Windows-specific dependencies

- **`BinaryFormatter` (missed by earlier versions).** Used by `Settings.cs`, `Tools/Serializer.cs` and
  `Tools/Project.cs`. It was removed from modern .NET: on .NET 11 it throws
  `PlatformNotSupportedException`. It stores settings, custom buttons, usage statistics, laser life counters,
  `.lps` project files and the emulator configuration. The port needs a new storage format, and cannot read
  files written by the Windows version without a converter.
- **Registry.** Serial port discovery (`ComWrapper/MySerial/SerialPort.cs:564`,
  `ComWrapper/RJCP/Native/WinNativeSerial.cs:92,120,152,176,186`) and a helper (`Tools/OSHelper.cs:960`).
- **`System.Management` (WMI).** **Corrected:** it is used, in `GrblCore.GetCH340Version`
  (`Core/GrblCore.cs:401`), to look up the CH340 USB driver.
- **DPAPI.** `Tools/DataProtector.cs`.
- **`Microsoft.VisualBasic`.** Seven files have an unused `using`. **Corrected:** this is not specific to
  Mono and is not a blocker. The namespace exists on .NET 11.
- **`System.Drawing`.** Value types such as `Color` and `PointF` are part of .NET on every platform. `Bitmap`
  and `Graphics` need the `System.Drawing.Common` package, which Microsoft supports on Windows only.

### UI coupling

`GrblCore` takes `Control`, `PreviewForm` and `JogForm` in its constructor (`Core/GrblCore.cs:346`) and calls
`MessageBox.Show`, `ShowDialog` and `OpenFileDialog`.

## 4. Serial implementations

| Implementation | Windows backend | macOS and Linux on .NET 11 |
|---|---|---|
| RJCP `SerialPortStream` | Win32 and registry | Needs `libnserial.so.1`, which is neither in the repository nor installed. **Corrected:** earlier versions said `libusb`. |
| `MySerialPort.SerialPort` | Win32 | Needs `MonoPosixHelper`, which only Mono provides. **Corrected:** this is a fork of Mono's `SerialPort`, not a WinForms control. |
| Telnet, ESP8266 WebSocket | Managed | Managed sockets. **Assumed** portable. |

**No USB serial implementation in this repository works on macOS as it stands.** `System.IO.Ports` is recommended for Phase 06
(R4 in `ROADMAP.md`). It opened, read, wrote and closed a virtual terminal on this Mac on 2026-12-31. Candidates:

- `System.IO.Ports` (NuGet 11.0.1, Microsoft). Native packages for `osx-arm64` and `linux-x64` are published.
- `SerialPortStream` (NuGet 2.4.2, the library vendored here), plus building `libnserial` for each platform.

**Corrected:** `Nerdbank.SerialPort`, `Nerdbank.Serial` and `SerialPort4Net`, suggested in earlier documents,
do not exist on NuGet (checked 2026-12-30). Do not install a package with one of these names if it appears
later: it would not be something this project has evaluated.

## 5. Emulator

**Not going to be ported.** GRBL's own firmware, built as a normal program, takes its place in tests; see
`phases/02c-parser-corrections.md`. The findings below stay as a record.

`GrblEmulator/Grblv11Emulator.cs` simulates a controller in-process.

- **Input:** `ManageMessage(byte[])`. **Output:** a `SendMessage` delegate passed to the constructor.
  **Corrected:** this is a usable test seam and does not involve WinForms.
- **Real-time bytes:** `0x18` reset, `0x3F` (`?`) status, `0x21` (`!`) feed hold, `0x7E` (`~`) resume.
  **Corrected:** earlier versions gave feed hold as `0x1F`, which is wrong. The application sends `0x21` too
  (`Core/GrblCore.cs:1576`).
- **Lines:** `$$`, `$n=value`, `$C`, `$H` (waits 2 s), `$I` and `$J=`. Everything else goes through
  `StatePositionBuilder.AnalyzeCommand` and sleeps for the computed duration.
- **Status report:** state, `MPos` and optionally `WCO`.

**Corrected:** it does not implement the full GRBL 1.1 protocol. It has no alarms, `$X`, `$G`, `$#`, overrides,
jog cancel or safety door, and it reports no feed, spindle or buffer fields. Unknown commands get `ok`. The
switches for random errors and missing `ok` replies are constants set to `false`. A passing emulator test
therefore says nothing about error handling.

**Corrected:** it does not run outside Windows as it stands. It depends on `Tools.HiResTimer` (`kernel32.dll`),
`Tools.Serializer` (`BinaryFormatter`), `Tools.ThreadObject` (WinForms), `GrblCore.DataPath`,
`StatePositionBuilder` (migrated in Phase 02B) and `GrblConfST` (not migrated yet).

`GrblEmulator/WebsocketEmulator.cs` serves the emulator at `ws://127.0.0.1:81`.

## 6. Baseline build

- **As published, it fails on macOS:** the .NET SDK has no .NET Framework 4.0 reference assemblies (`MSB3644`).
- **Corrected: this is not a hard blocker.** With the reference assemblies from the installed Mono, all 751
  files compile unmodified. The result cannot open windows, but its parser and other non-UI code can be called
  from tests. Commands are in `docs/development/building.md`.

## 7. Dependency plan (Proposed)

| Dependency | Plan |
|---|---|
| WinForms | Replace. Avalonia 12.2.2 is the candidate. |
| .NET Framework 4.0 | Replace with `net11.0`, accepted 2026-12-30; see `docs/architecture/overview.md`. |
| `System.Drawing` GDI+ | Replace with SkiaSharp (R2). |
| SharpGL | Replace with a 2D preview. Defer 3D. |
| `BinaryFormatter` | Replace with a documented format such as JSON. |
| Serial | `System.IO.Ports` (R4); see §4. |
| Clipper | Keep the vendored source. |
| CsPotrace | Keep the tracing code. Replace its `Bitmap` input and GDI+ exporter. |
| WebSocketSharp | Postponed with WiFi connections. |
| AutoTrace | Postponed. Centerline tracing needs a macOS and Linux build of AutoTrace or another tracer. |
| DPAPI | Replace with a cross-platform method. |
| Registry, WMI, `nvapi`, `ntdll`, theming | Drop on macOS and Linux. |

## 8. Reusable components

| Component | Files | Portable? |
|---|---|---|
| G-code parser and state | `GrblCommand.cs`, `StateBuilder.cs` | Yes. Migrated in Phase 02B, except for controller responses and preview code. |
| G-code file analysis | `GrblFile.cs` | Partly. Loading, analysis and ranges were migrated in Phase 02B. Drawing and image conversion are not portable. |
| Controller configuration | `GrblConfST`, `GrblVersionInfo` in `Core/GrblCore.cs` | Yes, once separated from the error-code tables. |
| Hershey font | `Hershey/Hershey.cs` | Yes. It imports no WinForms or `System.Drawing`. |
| JSON parser | `Tools/Json.cs` | Yes. It uses reflection, not `DataContract`. .NET's built-in `System.Text.Json` is an alternative. |
| Dialects | `Core/MarlinCore.cs`, `SmoothieCore.cs`, `VigoCore.cs` | Subclasses of `GrblCore`, so they depend on its separation from the UI. |
| Settings | `Tools/RetainedSetting.cs`, `Settings.cs` | **Corrected:** no. Both rely on `BinaryFormatter`. |
| Logger | `Logger/` | Partly. It gets its path from `GrblCore.DataPath`. |

## 9. Components requiring modification

| Component | Change needed |
|---|---|
| `GrblCore` | Separate the protocol from the WinForms constructor and dialogs. |
| `Tools/HiResTimer.cs` | Replace with `System.Diagnostics.Stopwatch`. The emulator and `GrblFile` depend on it. |
| `Tools/ThreadClass.cs` | Remove the `Application.ApplicationExit` hook. |
| `Tools/OSHelper.cs` | Separate the portable helpers from the Win32 and registry code. |

## 10. Components requiring replacement

The WinForms UI, SharpGL, `ComWrapper/MySerial/`, settings and project storage, `Tools/DataProtector.cs`,
`Tools/WinAPI.cs` and `Autotrace/autotrace.exe`. See §7.

## 11. Native Apple Silicon blockers

1. WinForms: every window must be rebuilt.
2. GDI+ (`Bitmap`, `Graphics`) in the preview, imaging and SVG code.
3. USB serial: no working implementation; see §4.
4. `BinaryFormatter`: settings, project files and the emulator; see §3.
5. Win32 imports and the registry; see §3.
6. SharpGL and `autotrace.exe`: Windows binaries.

## 12. Runtime differences from .NET Framework

Identical source gives different numbers on the two runtimes. Measured on .NET 11.0.1 and on Mono 6.14.1,
which stands in for .NET Framework. **Assumed:** .NET Framework on Windows gives the same results as Mono.

| Operation | .NET Framework | .NET 11 | Affects |
|---|---|---|---|
| `TimeSpan.FromMinutes(double)` | Rounds to 1 ms | Keeps 100 ns | Job time estimates. 1000 moves of 0.085 mm at F3000 take 1.7 s; the original reports 2.0 s. |
| `(decimal)double` | Rounds to 15 digits | Exact, up to 29 digits | Arc ranges and lengths. New in .NET 11. |
| `Math.Round(double, digits)` | Multiplies, rounds and divides, which can change the last digit | Exact | Quadrant of arcs that start or end exactly at X0 or Y0, so the port rounds the old way there (`Round14`). Upstream also formats raster G-code with it. New in .NET 11. |
| `(double)decimal` | Last digit can be off when the number has more than 15 digits | Nearest `double` | Arcs at coordinates with that many digits, which is not realistic. Up to 11 digits, 300,000 random numbers gave the same result. |
| `double.ToString()` | 15 digits | Shortest exact form | Generated G-code text. `0.1 + 0.2` gives `0.3` and `0.30000000000000004`. |
| `ToUpper()` on letters outside ASCII | `µ` stays `µ` | `µ` becomes `Μ` | Nothing in valid G-code, where such letters appear only in comments. |

Microsoft lists both changes that are new in .NET 11 at
<https://learn.microsoft.com/en-us/dotnet/core/compatibility/11>, and shows how to reproduce the old `decimal`
rounding.

Comparisons against the original must allow for these. They matter most in the phases that generate G-code.

## 13. Linux and Windows

- **Linux:** the same blockers as macOS. Not built or tested yet.
- **Windows:** not built or tested in this project. The native port should also build there once GDI+, Win32
  and registry code stay out of the shared projects.

## 14. Outstanding decisions requiring human approval

R1 to R13 in `ROADMAP.md`, each with a recommendation, a reason and the phase that needs it. They cover the UI framework, serial
library, settings format, imaging library and SVG reader named here before. The centerline tracer is postponed.

Accepted on 2026-12-31: fixing the parsing defects in Phase 02C, and the simulated GRBL.

Accepted on 2026-12-30: the target framework (`net11.0`), the migration approach
(`docs/architecture/decisions/0001-incremental-port.md`) and the decisions in the Phase 02B plan.
