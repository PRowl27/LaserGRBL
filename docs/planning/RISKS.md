# Risk register

**Status: Phase 01 — feasibility complete. Phase 02A — Foundation complete.** Supersedes the "Unverified /
Open" statuses below, which were carried over from the prior audit and are not independently
verified.

## Phase 02A results

Phase 02A established the portable build and test foundation. Results:

| Check | Result |
|---|---|
| Portable Core project | **SUCCEEDED** — `lasergrbl-native/src/Core/Core.csproj` builds (net11.0). |
| Test project | **SUCCEEDED** — `lasergrbl-native/tests/Core.Tests/Core.Tests.csproj` builds. |
| Test execution | **PASSED** — 1 test, 0 failed, on macOS ARM64 (net11.0). |

**Files added:**
- `lasergrbl-native/src/Core/Foundation.cs` — portable foundation marker.
- `lasergrbl-native/tests/Core.Tests/Core.Tests.csproj` — test project referencing `Core`.
- `lasergrbl-native/tests/Core.Tests/FoundationTests.cs` — minimal infrastructure test.

**Caveat:** this verifies the build and test infrastructure only. It does **not** verify any
migrated behavior, because Phase 02A does not migrate `GrblCore`. Cross-compilation alone does not
prove runtime compatibility — the test is an infrastructure test, not a behavioral test.

## Hypothesis policy

Entries in the **Open** column are *proposed mitigations*, not accepted decisions. Do not install or
upgrade any of them merely because they appear here. In particular: **do not start installing every
suggested replacement library.** The first usable milestone involves loading existing `.nc` files,
not generating G-code from images. Raster conversion, vector tracing and advanced preview rendering
can remain outside the critical path.

## Confirmed findings

| Risk | Status | Evidence |
|---|---|---|
| **Baseline build cannot run on macOS** | **Confirmed blocker** | `dotnet build LaserGRBL/LaserGRBL.csproj -v minimal` → `Build FAILED.` `error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found.` |
| **WinForms has no macOS/Linux implementation** | **Confirmed blocker** | `System.Windows.Forms` referenced throughout `LaserGRBL/`; no cross-platform equivalent in .NET 10/11. |
| **`.NET Framework 4.0` target** | **Confirmed blocker** | `TargetFrameworkVersion="v4.0"` in `LaserGRBL/LaserGRBL.csproj`. |
| **`GrblCore` coupled to UI** | **Confirmed** | `GrblCore` constructor takes `Control`, `PreviewForm`, `JogForm`; directly instantiates UI forms, calls `MessageBox.Show`/`OpenFileDialog`/`ImageCodecInfo`/`Settings.GetObject`. |
| **`lasergrbl-native/` skeleton disconnected** | **Confirmed** | `Desktop.csproj` has no `ProjectReference` to `Core`/`Protocol`/`Serial`/`Imaging`. |
| **Test project is a placeholder** | **Confirmed** | `LaserGRBL.Tests/LaserGRBL.Tests.csproj` targets `netcoreapp3.1` with `UseWindowsForms=true`, not referenced from `LaserGRBL.sln`. |
| **Upstream tracking** | **Mitigated** | `origin` = fork, `upstream` = arkypita/LaserGRBL. See §1.1. |

## Open risks (proposed mitigations — not accepted)

| Risk | Proposed mitigation | Notes |
|---|---|---|
| **Win32 P/Invoke layer** | Split by `#if` platform | `Tools/WinAPI.cs`, `Tools/OSHelper.cs`, `Tools/HiResTimer.cs`, `Tools/TaskScheduler.cs`, `UserControls/ThemeMgr.cs`, `UserControls/FlatComboBox.cs`, `RJCP/Native/WinNativeSerial.cs`. |
| **Registry access (`HARDWARE\DEVICEMAP\SERIALCOMM`)** | Cross-platform device enumeration | `ComWrapper/MySerial/SerialPort.cs:564`, `RJCP/Native/WinNativeSerial.cs:92,120,152,176,186`, `Tools/OSHelper.cs:960`. |
| **`Microsoft.VisualBasic` (Mono-only) `using`** | Remove dead weight | `Tools/HiResTimer.cs:12`, `Tools/Serializer.cs:7`. No VB-specific constructs found — dead weight, not a hard blocker. |
| **`System.Drawing`** | SkiaSharp | `Tools/Graph.cs`, `Tools/DoubleBufferBmp.cs`, `SharpGL/`, `EmulatorUI.cs`. Investigate actual use first; defer rendering decisions until preview requirements are known. |
| **`System.Management`** | Replace — likely only used for machine detection | Referenced in `LaserGRBL.csproj`; no direct usage found in source. |
| **`MySerialPort` (WinForms serial)** | `RJCP.SerialPortStream` | `ComWrapper/MySerial/SerialPort.cs` — Windows-only. |
| **`SharpGL` OpenGL scene graph** | SkiaSharp / Avalonia rendering | `SharpGL/` — heavy, deferred. |
| **`Clipper` native C++** | `ClipperLib` or `potrace` | `Clipper/Clipper.cs`. Verify the existing implementation and licensing; these aren't interchangeable. |
| **`CsPotrace`** | `potrace` CLI (installed, 1.16) | `Autotrace/Autotrace.cs`. Compare functionality, distribution and integration costs first. |
| **`Autotrace` (Hershey, `autotrace.exe`)** | `libart` CLI (installed, 2.3.21) | `Autotrace/autotrace.exe`. Verify actual functionality; libart is not automatically a substitute for AutoTrace. |
| **`TaskScheduler` (Windows Task Scheduler)** | Cross-platform scheduler | `Tools/TaskScheduler.cs`. |
| **`DataProtector` (DP API)** | Cross-platform file encryption | `Tools/DataProtector.cs`. |
| **`OSHelper` Win32 sections** | Cross-platform file/system helpers | `Tools/OSHelper.cs`. |
| **`HiResTimer` QPC drift** | Cross-platform high-resolution timer | `Tools/HiResTimer.cs` — QPC frequency correction logic. |
| **Upstream divergence** | Preserve reference and document changes; prefer small migrations | Original source remains unchanged unless a separately approved compatibility fix is required. |
| **Protocol behavior regression** | Existing emulator, mocks and regression tests after verification | `GrblEmulator/Grblv11Emulator.cs`. |
| **Physical machine safety** | Hardware isolation and human-gated validation | No hardware connected; no commands sent to physical GRBL. |
| **Cross-platform build mismatch** | Separate build, launch and runtime verification | Baseline build fails on macOS. |
| **Legacy UI coupling** | Audit source boundaries before choosing migration sequence | `GrblCore` constructor takes `Control`, `PreviewForm`, `JogForm`; directly instantiates UI forms. |
| **Dependency or licensing issues** | Verify packages, binaries, attribution and distribution requirements | `WebSocketSharp` is referenced implicitly; not vendored in the repo. |
| **Agent overwriting user work** | Git status checks, focused branches and explicit approval for destructive actions | Only `PROMPT.md` is modified; `lasergrbl-native/` is pre-existing. |

## Notes

- **Confirmed fixable**: the `Microsoft.VisualBasic` `using` directives in `Tools/HiResTimer.cs` and
  `Tools/Serializer.cs` are dead weight — no VB-specific constructs are used, so removing them makes
  both files portable. Remove them in the new port only after compiling the files and checking their
  transitive dependencies.
- **Confirmed**: the baseline build fails on macOS due to missing .NET Framework 4.0 reference
  assemblies. This is a hard blocker for building the unmodified source.
- **Confirmed**: the `lasergrbl-native/` skeleton is disconnected — no `ProjectReference` chains.
- **Open**: all remaining risks are unverified and require investigation in Phase 02.