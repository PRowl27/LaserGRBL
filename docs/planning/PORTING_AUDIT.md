# Porting audit

Status: Preliminary findings supplied with the original agent instructions. Not independently verified during this documentation refactor.

## Evidence policy

Classify findings as:

- Verified: directly inspected and supported by source paths, commands or reproducible results.
- Source-reported: supplied in the existing audit but not yet independently checked.
- Assumed: working hypothesis requiring verification.
- Proposed: candidate implementation or dependency.
- Blocked: verification unavailable; state why.

Classify source areas as verified portable, potentially reusable, requires modification or requires replacement. Do not interpret “potentially reusable” as permission to copy unchanged.

## Existing audit findings (source-reported)

**Repository state (audited):**

| Item | Finding |
|---|---|
| `.cs` files | 752 |
| Framework | .NET Framework 4.0 (`TargetFrameworkVersion="v4.0"`) |
| UI | WinForms (`System.Windows.Forms`) |
| Tests | `LaserGRBL.Tests` targets `netcoreapp3.1` but **ProjectReferences the WinForms project**, so it cannot actually run on Linux — the test project is a placeholder, not a working cross-platform test suite. |
| Serial | Two parallel implementations: `MySerialPort.SerialPort` (WinForms component, Windows-only) and `RJCP` (Ricardo J. Perez serial wrapper, with a `Platform` abstraction: `WinNativeSerial` vs `UnixNativeSerial`). The Unix path is itself a Windows DLL wrapper (`libusb0.dll`), so it does **not** work on Linux/macOS. |
| 3D preview | `SharpGL` (OpenGL scene graph) + `SkiaSharp` DIBSection fallback |
| Native binaries | `Clipper` (C++), `CsPotrace` (C# wrapper around the `potrace` binary), `Autotrace` (Hershey vector font tracing, `autotrace.exe`) |
| Windows-only helpers | `Tools/WinAPI.cs`, `Tools/OSHelper.cs`, `Tools/HiResTimer.cs` (`PerformanceCounter`), `Tools/TaskScheduler.cs` (Windows Task Scheduler), `Tools/DataProtector.cs` (DP API), `UrlManager.cs`, `Program.cs` |
| **Emulator** | `GrblEmulator/` contains `Grblv11Emulator` and `WebsocketEmulator` — a full in-process GRBL v1.1 emulator. This is the single most valuable asset in the repo for testing without hardware. |

**License:** GPLv3 (see `LICENSE.md`).

## Existing dependency matrix (source-reported, replacements proposed)

| Existing dependency | Status | Replacement | Notes |
|---|---|---|---|
| WinForms | Replace | Avalonia | Main UI. |
| `System.Drawing` | Replace | SkiaSharp | Bitmap handling, image import. |
| `System.Management` | Replace | — | Windows WMI; likely only used for machine detection. |
| `System.Windows.Forms` serial (`MySerialPort.SerialPort`) | Replace | Cross-platform serial abstraction | Windows-only WinForms component. |
| RJCP `WinNativeSerial` | Replace | — | Windows native serial. |
| RJCP `UnixNativeSerial` (`libusb0.dll`) | Replace | `Nerdbank.Serial` (libusb) or `SerialPort4Net` | The existing "Unix" path is a Windows DLL wrapper, so it does not work on Linux/macOS. |
| SharpGL (OpenGL scene graph) | Replace | SkiaSharp | 3D preview; heavy, deferred to Phase 3. |
| `Clipper` (native C++ binary) | Replace | `ClipperLib` (C# port, NuGet) | Cross-platform. |
| `CsPotrace` (potrace wrapper) | Replace | `libpotrace` native or `potrace` CLI | On macOS/Linux. |
| `Autotrace` (Hershey, `autotrace.exe`) | Replace | `autotrace` CLI (libart) or SkiaSharp | Hershey vector font tracing. |
| `Tools/HiResTimer.cs` (`PerformanceCounter`) | Replace | `System.Diagnostics.Stopwatch` | |
| `Tools/TaskScheduler.cs` (Windows Task Scheduler) | Replace | Cross-platform scheduler or background thread | |
| `Tools/OSHelper.cs` (Win32) | Replace | Cross-platform file/system helpers | |
| `Tools/DataProtector.cs` (DP API) | Replace | Cross-platform file encryption | DPAPI is Windows-only. |
| `Program.cs` `FixTLS()` | Replace | `ServicePointManager` TLS 1.2 on modern runtimes | Already a fallback; modern runtimes handle this. |
| `Program.cs` `GraphicInitializer` (NVIDIA `nvapi` DllImport) | Replace | — | NVIDIA Optimus hack, Windows-only. |
| `UrlManager.cs` | Replace | `System.Net.Http` / `HttpClient` | |

**Keep as-is (portable already):** `Core/`, `Protocol/`, `SvgLibrary/`, `Logger/`,
`Tools/Json.cs`, `Tools/Graph.cs`, `Tools/MobileAverageCalculator.cs`, `Tools/RetainedSetting.cs`,
`Tools/ThreadClass.cs`, `MathHelper.cs`, `ComWrapper/` protocol code (the GRBL protocol
layer itself is platform-independent).

## Verification priorities

1.  Confirm revision, file count, project files and target frameworks.
2.  Verify test project references and whether tests can run on each platform.
3.  Trace serial implementations and native library loading on each target.
4.  Inspect SharpGL, SkiaSharp, Clipper, Potrace and Autotrace dependencies.
5.  Trace Windows-specific helper usage and indirect dependencies.
6.  Inspect emulator interfaces, supported protocol behavior and limitations.
7.  Confirm licensing, upstream preservation and packaging requirements.

## Open decisions

- Target framework and SDK version.
- UI framework.
- Serial implementation and interface.
- Imaging and vectorization replacements.
- Preview architecture.
- Repository layout and upstream tracking strategy.
- CI matrix and packaging.

## Evidence log

Add entries as verification proceeds:

| Date / revision | Finding                                                             | Evidence              | Classification  | Impact                       |
|-----------------|---------------------------------------------------------------------|-----------------------|-----------------|------------------------------|
| Pending         | No independent source audit performed during documentation refactor | Original instructions | Source-reported | Verify before implementation |
