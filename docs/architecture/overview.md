# Architecture overview

**Status: Verified by inspection on macOS ARM64 (dotnet 11.0.101).** Supersedes the "Proposed /
requires verification" content below, which is retained where it is still a live question.

## Current architecture (Verified)

The repository is a single WinForms / .NET Framework 4.0 application in `LaserGRBL/`, plus a
pre-existing but **empty and disconnected** `lasergrbl-native/` skeleton.

```
LaserGRBL/
├── Core/GrblCore.cs            GRBL v1.1 protocol + G-code dialects (Marlin/Smoothie/Vigo)
│                                Monolithic class; UI- and serial-coupled.
├── ComWrapper/
│   ├── MySerial/                WinForms serial component (Windows-only, dead weight)
│   ├── RJCP/                   RJCP.IO.Ports — managed portable serial (the portable layer)
│   ├── WebSocket/               WebSocketSharp (LaserWeb / ESP8266)
│   └── Emulator.cs             Emulator facade → GrblEmulator.Grblv11Emulator
├── GrblEmulator/               In-process GRBL v1.1 emulator (protocol logic portable)
├── Tools/                      Settings, Logger, Json, HiResTimer, Win32 helpers
├── SharpGL/                    OpenGL scene graph (3D preview) — Windows-only
├── RasterConverter/           Image → G-code
├── Hershey/                   Vector font tracing
├── Autotrace/                 Hershey tracing via autotrace.exe (Windows)
├── Clipper/                   Native C++ binary (Windows)
├── Obj3D/                     3D OBJ/STL (WinForms)
├── Generator/                 Cutting test / power-vs-speed / shake test forms
└── LaserGRBL.csproj           TargetFrameworkVersion v4.0, WinForms
```

**Key structural fact:** `GrblCore` is *not* a portable core. Its constructor is
`GrblCore(Control syncroObject, PreviewForm cbform, JogForm jogform)` and it directly instantiates
UI forms, calls `FormsHelper.MainForm`, `ShowDialog`, `MessageBox.Show`, `OpenFileDialog`,
`ImageFormat`/`ImageCodecInfo` and `Settings.GetObject/SetObject`. The "portable" protocol
(`GrblVersionInfo`, `GrblConfST`, `GrblCommand`, `ContinuousJog`, `TimeProjection`) is interleaved
with this coupling inside the same file.

## Proposed dependency direction (retained, now with verified evidence)

``` text
Desktop (Avalonia, net11.0)
    |
Application / Core (net11.0)
    |--- G-code parsing and job logic      (Core/, partially portable)
    |--- GRBL protocol                     (Core/GrblCore.cs, partially portable)
    |--- Imaging abstractions             (RasterConverter/, Hershey/, Autotrace/)
    |--- Serial abstraction               (ComWrapper/RJCP/, portable)
             |
        Platform transport                (RJCP/Native/Unix/, libusb)
```

The UI must not own protocol state or serial transport details. The protocol must not depend on
WinForms or a specific UI framework.

## Proposed modules (retained)

- **Core:** portable application logic and job management.
- **Protocol:** GRBL protocol + G-code parsing, subject to verified source boundaries.
- **Serial:** transport abstraction and platform implementation.
- **Imaging:** raster/vector conversion.
- **Desktop:** cross-platform presentation.
- **Tests:** unit, regression, emulator and integration tests.

Do not create every module in advance. Introduce boundaries when evidence supports them.

## Verified evidence for the proposed direction

- **Avalonia 12.2.2 builds natively on macOS ARM64** with dotnet 11.0.101.
  `dotnet build lasergrbl-native/src/Desktop/Desktop.csproj` → `Build succeeded. 0 Warning(s) 0 Error(s)`.
- **The `lasergrbl-native/` skeleton is disconnected**: `Desktop.csproj` has no `ProjectReference`
  to `Core`, `Protocol`, `Serial` or `Imaging`. The five projects build only as standalone
  placeholders.
- **`RJCP.SerialPortStream` is the existing portable serial layer** and is already compiled into
  the WinForms project. `RJCP/Native/Unix/` is the genuine libusb path (the prior audit's claim
  that it is a Windows `libusb0.dll` wrapper is **incorrect**).
- **`RJCP.IO.Ports` supports `#if NETSTANDARD1_5 || NET45`** and auto-selects the native
  implementation per platform — a clean split point.
- **Baseline build fails** on macOS: `.NET Framework 4.0` reference assemblies are unavailable.
  See `docs/planning/PORTING_AUDIT.md` §6.

## Open questions

- Existing module boundaries and UI coupling — **Answered**: `GrblCore` is monolithic and
  UI-coupled; see `PORTING_AUDIT.md` §9.
- Emulator integration strategy — **Answered**: drive `Grblv11Emulator` through its `SendMessage`
  event; see `PORTING_AUDIT.md` §5.
- Serial transport and async model — **Answered**: `RJCP.SerialPortStream` + libusb on Unix/macOS,
  `WinNativeSerial` on Windows.
- Target framework and UI framework — **Open**: `net11.0` + Avalonia is the working proposal.
- Repository layout and upstream tracking strategy — **Open**: `lasergrbl-native/` layout is
  unverified; `original/` is empty.
- Packaging and upstream synchronization — **Open**.