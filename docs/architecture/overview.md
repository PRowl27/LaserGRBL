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
├── Generator/                 Cutting test / power-vs-speed / shake test forms
└── LaserGRBL.csproj           TargetFrameworkVersion v4.0, WinForms
```

**Key structural fact:** `GrblCore` is *not* a portable core. Its constructor is
`GrblCore(Control syncroObject, PreviewForm cbform, JogForm jogform)` and it directly instantiates
UI forms, calls `FormsHelper.MainForm`, `ShowDialog`, `MessageBox.Show`, `OpenFileDialog`,
`ImageFormat`/`ImageCodecInfo` and `Settings.GetObject/SetObject`. The "portable" protocol
(`GrblVersionInfo`, `GrblConfST`, `GrblCommand`, `ContinuousJog`, `TimeProjection`) is interleaved
with this coupling inside the same file.

**Phase 02A outcome:** a portable `Core` project and a test project referencing it have been
established in `lasergrbl-native/`. The `Core` project builds and the test executes natively on
macOS ARM64. No `GrblCore` code has been migrated.

**Phase 02A outcome:** a portable `Core` project and a test project referencing it have been
established in `lasergrbl-native/`. The `Core` project builds and the test executes natively on
macOS ARM64. No `GrblCore` code has been migrated.

**Phase 02A outcome:** a portable `Core` project and a test project referencing it have been
established in `lasergrbl-native/`. The `Core` project builds and the test executes natively on
macOS ARM64. No `GrblCore` code has been migrated.

## Upstream tracking (Verified)

Per the repository configuration, `origin` points to the maintainer's fork and `upstream` points to
the original project.

```
arkypita/LaserGRBL          upstream remote
                            — original project, reference baseline
PRowl27/LaserGRBL           origin remote
                            — this fork
port-to-native              local branch
                            — migration work
```

**No submodule is used.** The original source is already in the repository tree, so a remote plus a
documented baseline commit is sufficient for source comparison. A submodule would add maintenance
cost without adding capability at this stage.

**Note:** this strategy was **proposed** in the prior audit and is now the configured state. It was
not independently verified against the upstream repository contents; the upstream revision must be
confirmed by running `git log upstream/master --oneline -10` before relying on it.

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

## Framework decision (Proposed — not accepted)

**Decision: Pending.** The working proposal is `net11.0` + Avalonia 12.2.2. This is **not** an
accepted target. Per `AGENTS.md`, treat Avalonia, target framework versions and dependency
replacements as proposals until verified and accepted.

**Evidence:**

| Question | Answer |
|---|---|
| Which SDK is installed and working? | dotnet 11.0.101 (`/opt/homebrew/Cellar/dotnet/11.0.101/`). |
| Which target frameworks are supported for the intended lifetime of the project? | net8.0, net9.0, net10.0, net11.0 — all supported by SDK 11. |
| Which framework supports the necessary dependencies on all three operating systems? | Avalonia (managed, cross-platform). |
| Which framework is easiest to maintain and distribute? | Avalonia (managed, cross-platform). |

**Rationale:** `net11.0` is the natural target given the installed SDK, and Avalonia 12.2.2 is
verified to build natively on macOS ARM64. However, this is a **proposal**, not an accepted decision.
Before choosing a framework, verify lifecycle, source compatibility, macOS ARM64 / Linux / Windows
target support and packaging requirements. Do not upgrade the framework solely because it is newer.

**Note:** the existing `lasergrbl-native/src/Core/Core.csproj` already targets `net11.0` with
`ImplicitUsings: enable` and `Nullable: enable`. This is the basis for the proposal.

## Open questions

- Existing module boundaries and UI coupling — **Answered**: `GrblCore` is monolithic and
  UI-coupled; see `PORTING_AUDIT.md` §9.
- Emulator integration strategy — **Answered**: drive `Grblv11Emulator` through its `SendMessage`
  event; see `PORTING_AUDIT.md` §5.
- Serial transport and async model — **Answered**: `RJCP.SerialPortStream` + libusb on Unix/macOS,
  `WinNativeSerial` on Windows.
- Target framework and UI framework — **Proposed**: `net11.0` + Avalonia 12.2.2 is the working
  proposal, not accepted.
- Repository layout and upstream tracking strategy — **Answered**: `origin` = fork, `upstream` =
  arkypita/LaserGRBL, no submodule.
- Packaging and upstream synchronization — **Open**.