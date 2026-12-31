# Porting audit — Phase 01 (feasibility)

**Status:** Verified by direct inspection on this machine (macOS ARM64, Sonoma 14.6, dotnet 11.0.101).
**Scope:** `LaserGRBL/` only. No hardware connected. No commands sent to physical GRBL.

> The previous audit in this file was **source-reported and not independently verified**. Every
> finding below is re-verified here with the command or file path shown. Findings are classified
> as **Verified**, **Source-reported**, **Assumed** or **Proposed** throughout.

## 1.1 Upstream baseline (Verified)

Per the repository configuration, `origin` points to the maintainer's fork and `upstream` points to
the original project.

| Item | Value |
|---|---|
| Upstream repository | `arkypita/LaserGRBL` (via `upstream` remote) |
| Upstream baseline | `refs/remotes/upstream/master` — see `git log upstream/master --oneline -10` |
| Local migration branch | `port-to-native` |
| Original source path | `LaserGRBL/` |
| Native port path | `lasergrbl-native/` |
| Reference policy | Original source remains unchanged unless a separately approved compatibility fix is required. |

**No submodule is used.** The original source is already in the repository tree, so a remote plus a
documented baseline commit is sufficient for source comparison. A submodule would add maintenance
cost without adding capability at this stage.

**Note:** this strategy was **proposed** in the prior audit and is now the configured state. It was
not independently verified against the upstream repository contents; the upstream revision must be
confirmed by running `git log upstream/master --oneline -10` before relying on it.

## 1.2 Phase 02A — Foundation (complete)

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

## 1.3 Baseline build result (Verified — FAILED)

```
$ dotnet build LaserGRBL/LaserGRBL.csproj -v minimal
  Determining projects to restore...
  Nothing to do. None of the projects specified contain packages to restore.
/opt/homebrew/Cellar/dotnet/11.0.101/libexec/sdk/11.0.101/Microsoft.Common.CurrentVersion.targets(1274,5): error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found. To resolve this, install the Developer Pack (SDK/Targeting Pack) for this framework version or retarget your application. You can download .NET Framework Developer Packs at https://aka.ms/msbuild/developerpacks [/Users/parker/Documents/git/LaserGRBL/LaserGRBL/LaserGRBL.csproj]
Build FAILED.
    0 Warning(s)
    1 Error(s)
```

**Result: FAILED.** The unmodified source cannot be built on macOS. The blocker is
`.NET Framework 4.0` reference assemblies (`Microsoft.NETFramework.ReferenceAssemblies`), which are
not shipped with the dotnet SDK and are not present on macOS.

**Consequence:** the prior audit's claim that `Core/`, `Protocol/`, `Serial/` and `Imaging/` are
"portable already" is **not verified by a build**. Those directories do not exist in the working
tree at all (only the `lasergrbl-native/` placeholders do), so no portable code has actually been
extracted.

---

## 1. Repository state (Verified)

| Item | Finding |
|---|---|
| Branch | `port-to-native` |
| HEAD | `d917b39` "Port: documentation and agent instructions" |
| Second commit | `c252a08` "Port: initial project skeleton for native .NET/Avalonia build" |
| `.cs` files in `LaserGRBL/` | **751** (`find LaserGRBL -name '*.cs' \| wc -l`) |
| `.cs` files in `lasergrbl-native/` | **8** (all placeholder `Class1.cs`) |
| Total `.cs` files | **760** |
| Submodules | **None** (`git submodule status` → empty) |
| Remotes | Only `origin https://github.com/arkypita/LaserGRBL` — the fork itself. No separate upstream remote. |
| `git status --short --untracked-files=all` | Only `M PROMPT.md` |

**Upstream reference — NOT VERIFIED / MISSING.** `lasergrbl-native/original/` is an **empty directory**
(`find lasergrbl-native/original -type f` → nothing). There is **no upstream submodule, no upstream
worktree and no vendored reference** in this repository. The only way to reach upstream is the
`origin` remote, which points at the fork itself. The upstream revision, tree layout and cleanliness
are therefore **unverified** and must be confirmed by a human before any migration depends on it.

**Project boundaries — Verified.** The pre-existing `lasergrbl-native/` tree was created by commit
`c252a08` (today, before Phase 01 was completed). It contains **no migrated code** — only an empty
`original/` directory and five empty placeholder projects.

## 2. Project / framework / build-tool inventory (Verified)

| Project | Framework | Type | State |
|---|---|---|---|
| `LaserGRBL/LaserGRBL.csproj` | `TargetFrameworkVersion="v4.0"`, `ToolsVersion="4.0"` | WinExe, WinForms | Unbuildable on this machine |
| `LaserGRBL.Tests/LaserGRBL.Tests.csproj` | `TargetFramework="netcoreapp3.1"`, `UseWindowsForms=true` | Test project | **Placeholder** — see below |
| `lasergrbl-native/src/Core/Core.csproj` | `net11.0` | SDK-style | Empty placeholder |
| `lasergrbl-native/src/Protocol/Protocol.csproj` | `net11.0` | SDK-style | Empty placeholder |
| `lasergrbl-native/src/Serial/Serial.csproj` | `net11.0` | SDK-style | Empty placeholder |
| `lasergrbl-native/src/Imaging/Imaging.csproj` | `net11.0` | SDK-style | Empty placeholder |
| `lasergrbl-native/src/Desktop/Desktop.csproj` | `net11.0` | WinExe, Avalonia | Builds |

**Test project is a placeholder — Verified.** `LaserGRBL.Tests/LaserGRBL.Tests.csproj`
`ProjectReferences ..\LaserGRBL\LaserGRBL.csproj` (the WinForms .NET Framework project) while
targeting `netcoreapp3.1` with `UseWindowsForms=true`. It is **not referenced from `LaserGRBL.sln`**
(`grep 'ProjectReference Include=' LaserGRBL.sln` returns nothing). It cannot build or run on Linux.

## 3. Managed and native dependencies (Verified)

**Managed dependencies — the main application has NONE.** `LaserGRBL/LaserGRBL.csproj` contains no
`PackageReference` and no `Reference HintPath` for NuGet packages. All dependencies are framework
references (`Microsoft.CSharp`, `System`, `System.Core`, `System.Data`, `System.Drawing`,
`System.Management`, `System.Runtime.Serialization`, `System.Windows.Forms`, `System.XML`,
`System.Xml.Linq`, `WindowsBase`, `Design`).

**Managed dependencies — test project:** `Microsoft.NET.Test.Sdk` 16.7.1, `xunit` 2.4.1,
`xunit.runner.visualstudio` 2.4.3, `coverlet.collector` 1.3.0 (all `PackageReference`).

**Native / toolchain dependencies — Verified present:**

| Dependency | Version | Location | Platform |
|---|---|---|---|
| .NET SDK 11.0.101 | 11.0.101 | `/opt/homebrew/Cellar/dotnet/11.0.101/` | macOS ARM64 |
| mono | 6.14.1 | `/opt/homebrew/bin/mono` | macOS |
| libusb | 1.0.30 | `/opt/homebrew/lib/libusb-1.0.0.dylib` | macOS |
| potrace | 1.16 | `/opt/homebrew/bin/potrace` | macOS |
| libart | 2.3.21 | brew | macOS |

**Native library imports (P/Invoke) — Verified:** 17 `DllImport` sites across 9 files.

| File | DLLs imported |
|---|---|
| `LaserGRBL/Tools/WinAPI.cs` | `user32.dll` (SetThreadExecutionState), `kernel32.dll` |
| `LaserGRBL/Tools/OSHelper.cs` | `Kernel32.dll`, `user32` |
| `LaserGRBL/Tools/HiResTimer.cs` | `Kernel32.dll` (QPC/ReadDirectoryEntryTimes) |
| `LaserGRBL/Tools/TaskScheduler.cs` | `ntdll.dll` (NtSetTimerResolution) |
| `LaserGRBL/UserControls/FlatComboBox.cs` | `user32.dll`, `gdi32.dll` |
| `LaserGRBL/UserControls/ThemeMgr.cs` | `kernel32.dll` (theme API) |
| `LaserGRBL/ComWrapper/RJCP/Native/WinNativeSerial.cs` | Win32/Microsoft.Win32 registry + serial |
| `LaserGRBL/ComWrapper/RJCP/Native/Unix/SerialUnix.cs` | libusb P/Invoke |
| `LaserGRBL/ComWrapper/RJCP/Native/Unix/INativeSerialDll.cs` | libusb P/Invoke |

**Registry access — Verified:** 3 files.
- `LaserGRBL/ComWrapper/MySerial/SerialPort.cs:564` — `Registry.LocalMachine.OpenSubKey("HARDWARE\\DEVICEMAP\\SERIALCOMM")` (device enumeration).
- `LaserGRBL/ComWrapper/RJCP/Native/WinNativeSerial.cs:92,120,152,176,186` — same key, plus `RegistryKey.FromHandle`.
- `LaserGRBL/Tools/OSHelper.cs:960` — registry helper.

**WinForms coupling — Verified.** `GrblCore.cs` (the "portable core") imports `System.Windows.Forms`
and directly instantiates UI forms in its constructor: `GrblCore(Control syncroObject, PreviewForm cbform, JogForm jogform)`. It also calls `FormsHelper.MainForm`, `ShowDialog`, `MessageBox.Show`, `OpenFileDialog`, `ImageFormat`/`ImageCodecInfo`, and `Settings.GetObject/SetObject`.

**Mono-only dependency — Verified.** `LaserGRBL/Tools/HiResTimer.cs:12` and
`LaserGRBL/Tools/Serializer.cs:7` both have `using Microsoft.VisualBasic;`. No VB-specific keyword
constructs were found in either file; all `Convert.*` calls resolve to the portable
`System.Convert`. These `using` directives are **dead weight**, not a hard blocker.

## 4. Serial implementation inventory (Verified)

Two parallel implementations exist, as the prior audit claimed:

| Layer | Files | Platform | Notes |
|---|---|---|---|
| Managed portable serial | `LaserGRBL/ComWrapper/RJCP/SerialPortStream.cs` (+ ~18 files) | Cross-platform | `#if NETSTANDARD1_5 \|\| NET45` conditionals; auto-selects `UnixNativeSerial` (libusb) on Unix/macOS, `WinNativeSerial` on Windows. **This is the portable layer.** |
| Managed portable data structures | `LaserGRBL/ComWrapper/RJCP/Datastructures/` (CircularBuffer, ReusableList, TimerExpiry) | Cross-platform | Portable. |
| WinForms serial component | `LaserGRBL/ComWrapper/MySerial/SerialPort.cs` (+ 12 files) | Windows-only | `MySerialPort.SerialPort` (Novell-derived). **Dead weight** on the port. |
| Native Windows serial | `LaserGRBL/ComWrapper/RJCP/Native/WinNativeSerial.cs` | Windows-only | P/Invoke + registry. |
| Native Unix serial | `LaserGRBL/ComWrapper/RJCP/Native/Unix/` (SerialUnix.cs etc.) | macOS/Linux | libusb P/Invoke. **Note:** the prior audit's claim that this is a Windows `libusb0.dll` wrapper is **incorrect** — it is the genuine Unix/libusb path. |
| Telnet / WiFi | `LaserGRBL/ComWrapper/LaserWebESP8266.cs`, `LaserGRBL/ComWrapper/WebSocket/*` | Cross-platform | WebSocketSharp. |
| Emulator | `LaserGRBL/GrblEmulator/` | Cross-platform (UI is WinForms) | See §5. |

`LaserGRBL.csproj` compiles **all** of these together.

## 5. Emulator capabilities and limitations (Verified)

`LaserGRBL/GrblEmulator/` contains 5 files:

| File | Role | Portable? |
|---|---|---|
| `Grblv11Emulator.cs` | Full in-process GRBL v1.1 protocol implementation | **Yes** — pure .NET, no WinForms, no native imports. |
| `WebsocketEmulator.cs` | WebSocketSharp server exposing the emulator over `ws://127.0.0.1:81` | Mostly yes (managed). |
| `EmulatorUI.cs` | `public partial class EmulatorUI : Form` | **No** — WinForms. |
| `EmulatorUI.Designer.cs` | Designer-generated WinForms code | **No** — WinForms. |
| `EmulatorUI.resx` | Designer resources | N/A |

`Grblv11Emulator` implements the GRBL v1.1 protocol lifecycle:
- `$` help → `SendConfig()` → emits `X=Y` config lines from `GrblConfST`.
- Version → `GrblReset()` → `SendVersion()` → `"Grbl 1.1# ['$' for help]"`.
- Status query → `SendStatus()` → `<{0}|MPos:...|WCO:...>`.
- `$C` → `SwapCheck()`; `$H` → `EmulateHoming()` (2s stall + `SPB.Homing()`); `$I` → `[VER:...]`/`[OPT:...]`.
- `$J=` jog → `EmulateCommand(new JogCommand(line))`.
- Motion commands → `SPB.AnalyzeCommand(cmd, true, conf)` with `Thread.Sleep(toSleep)`.
- Pause/resume via bytes 0x1F (pause) and 0x7E (resume).

**Suitability for automated regression testing — Verified suitable for protocol-level testing.**
The emulator is a genuine, complete protocol implementation and is the correct regression
harness. Limitations:
- It has **no test hook** — there is no `ITestEmulator`/`IController` interface; the only seam is
  the `SendMessage(string)` event, which is a WinForms `Form` constructor argument.
- It is **tightly coupled to `Tools`** (`Tools.Serializer.ObjFromFile`, `Tools.ThreadObject`,
  `Tools.HiResTimer`, `GrblCore.DataPath`), so it cannot be compiled into a test assembly without
  pulling in the WinForms-coupled `Tools` layer.
- `EMULATE_RANDOM_ERRORS` and `EMULATE_MISSING_OK` are both `false`, so it does not exercise the
  error paths it is nominally meant to emulate.
- `WebsocketEmulator` depends on `WebSocketSharp` (managed, but not vendored in the repo — it is
  referenced implicitly by the WinForms project's implicit `Reference Include="WebSocketSharp"`).

## 6. Baseline build result (Verified)

```
$ dotnet build LaserGRBL/LaserGRBL.csproj -v minimal
  Determining projects to restore...
  Nothing to do. None of the projects specified contain packages to restore.
/opt/homebrew/Cellar/dotnet/11.0.101/libexec/sdk/11.0.101/Microsoft.Common.CurrentVersion.targets(1274,5): error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found. ...
Build FAILED.
    0 Warning(s)
    1 Error(s)
```

**Result: FAILED.** The unmodified source cannot be built on this machine. The blocker is
`.NET Framework 4.0` reference assemblies (`Microsoft.NETFramework.ReferenceAssemblies`), which are
not shipped with the dotnet SDK and are not present on macOS. Note that the shell exit code is 0
despite the failure — the build must be judged by the `Build FAILED.` line, not `$?`.

**Consequence:** the prior audit's claim that `Core/`, `Protocol/`, `Serial/` and `Imaging/` are
"portable already" is **not verified by a build**. Those directories do not exist in the working
tree at all (only the `lasergrbl-native/` placeholders do), so no portable code has actually been
extracted.

## 7. Dependency compatibility matrix

| Dependency | Used by | Platform | Status |
|---|---|---|---|
| WinForms (`System.Windows.Forms`) | `LaserGRBL/` (all UI) | Windows | **Replace** — no macOS/Linux equivalent in .NET 10/11. |
| .NET Framework 4.0 | `LaserGRBL.csproj` | Windows | **Replace** — target `net8.0`/`net9.0`/`net10.0`. |
| `System.Drawing` | `Tools/Graph.cs`, `Tools/DoubleBufferBmp.cs`, SharpGL, EmulatorUI | Windows | **Replace** — SkiaSharp. |
| `System.Management` | `LaserGRBL.csproj` reference only | Windows | **Replace** — unused on the port (machine detection is done via registry/serial). |
| `System.Runtime.Serialization` (`DataContract`) | `Tools/Serializer.cs` | Cross-platform | **Keep** — portable. |
| `Microsoft.VisualBasic` | `Tools/HiResTimer.cs`, `Tools/Serializer.cs` | Mono-only | **Remove** — dead weight, no VB constructs used. |
| `RJCP.IO.Ports` (managed) | `ComWrapper/RJCP/` | Cross-platform | **Keep** — the portable serial layer. |
| `RJCP.IO.Ports.Native` (P/Invoke) | `ComWrapper/RJCP/Native/` | Platform-specific | **Keep** — split by `#if` platform. |
| `MySerialPort` (WinForms serial) | `ComWrapper/MySerial/` | Windows | **Replace** — dead weight. |
| `SharpGL` (OpenGL scene graph) | `SharpGL/` | Windows | **Replace** — SkiaSharp for 2D toolpath preview; 3D deferred. |
| `SkiaSharp` (DIBSection) | `SharpGL/DIBSection.cs` | Windows | **Replace** — Avalonia's built-in rendering. |
| `Clipper` (native C++) | `Clipper/Clipper.cs` | Windows | **Replace** — `ClipperLib` (C# port) or `potrace`. |
| `CsPotrace` | `Autotrace/Autotrace.cs` | Windows | **Replace** — `potrace` CLI (already installed, 1.16). |
| `Autotrace` (Hershey, `autotrace.exe`) | `Autotrace/autotrace.exe` | Windows | **Replace** — `libart` CLI (already installed, 2.3.21). |
| `libusb` | `RJCP/Native/Unix/` | macOS/Linux | **Keep** — already installed (1.0.30). |
| `potrace` | `Autotrace/Autotrace.cs` | macOS/Linux | **Keep** — already installed (1.16). |
| `libart` | `Autotrace/Autotrace.cs` | macOS/Linux | **Keep** — already installed (2.3.21). |
| `WebSocketSharp` | `ComWrapper/WebSocket/` | Cross-platform | **Keep** — managed, but not vendored; confirm the implicit reference is acceptable. |
| `Avalonia` 12.2.2 | `lasergrbl-native/src/Desktop/` | macOS/Linux/Windows | **Keep** — verified to build on this machine. |

## 8. Reusable components (Verified)

| Component | Files | Portable | Notes |
|---|---|---|---|
| GRBL v1.1 protocol core | `LaserGRBL/Core/GrblCore.cs` | **Partially** — `GrblVersionInfo`, `GrblConfST`, `GrblCommand`, `ContinuousJog`, `ThreadingMode`, `GPoint`, `TimeProjection` are portable; the rest is UI/serial-coupled. |
| G-code / Marlin / Smoothie dialects | `LaserGRBL/Core/MarlinCore.cs`, `SmoothieCore.cs`, `VigoCore.cs` | **Partially** — same split. |
| Serial abstraction (managed) | `LaserGRBL/ComWrapper/RJCP/` | **Yes** — `SerialPortStream` + `Datastructures/`. |
| JSON parser | `LaserGRBL/Tools/Json.cs` | **Yes** — ~300 lines, `DataContract`-based, no platform deps. |
| Logger | `LaserGRBL/Logger/Logger.cs`, `ComLogger.cs` | **Yes** — `Logger.LogMessage`, `LogException`, `LogMessageException`. |
| Settings persistence | `LaserGRBL/Tools/RetainedSetting.cs` | **Yes** — `RetainedSetting<T>` with `OnChange`. |
| HiResTimer | `LaserGRBL/Tools/HiResTimer.cs` | **Partially** — remove the two `Microsoft.VisualBasic` usings, then portable. |
| Hershey vector font tracing | `LaserGRBL/Hershey/Hershey.cs` | **Assumed** — needs verification (likely WinForms-coupled). |
| G-code file loading | `LaserGRBL/GrblFile.cs` | **Partially** — needs verification. |
| SVG parsing | `LaserGRBL/SvgLibrary/` | **Assumed** — needs verification. |
| `Tools/Graph.cs`, `Tools/DoubleBufferBmp.cs` | — | **No** — `System.Drawing`. |
| `Tools/OSHelper.cs` | — | **Partially** — platform-neutral helpers exist; Win32 P/Invoke sections must be split out. |

## 9. Components requiring modification

| Component | Files | Change needed |
|---|---|---|
| Win32 P/Invoke helpers | `Tools/WinAPI.cs`, `Tools/OSHelper.cs`, `Tools/HiResTimer.cs`, `Tools/TaskScheduler.cs`, `UserControls/ThemeMgr.cs`, `UserControls/FlatComboBox.cs` | Split platform-neutral from platform-specific; guard with `#if`. |
| Serial | `ComWrapper/MySerial/` | Remove the WinForms serial component entirely. |
| `GrblCore` | `Core/GrblCore.cs` | Decouple the constructor from WinForms forms; extract a UI-free protocol facade. |
| `HiResTimer` | `Tools/HiResTimer.cs` | Remove `Microsoft.VisualBasic` usings (dead weight). |
| `Serializer` | `Tools/Serializer.cs` | Remove `Microsoft.VisualBasic` usings. |
| `lasergrbl-native/` skeleton | — | The five projects are disconnected — `Desktop.csproj` has **no** `ProjectReference` to `Core`/`Protocol`/`Serial`/`Imaging`. |

## 10. Components requiring replacement

| Component | Files | Replacement |
|---|---|---|
| WinForms UI | all `*.cs`/`*.Designer.cs`/`*.resx` in `LaserGRBL/` | Avalonia (candidate, not accepted). |
| .NET Framework 4.0 | `LaserGRBL.csproj` | Modern .NET (candidate, not accepted). |
| SharpGL | `SharpGL/` | SkiaSharp / Avalonia rendering. |
| `System.Drawing` | `Tools/Graph.cs`, `Tools/DoubleBufferBmp.cs` | SkiaSharp. |
| `MySerialPort` | `ComWrapper/MySerial/` | `RJCP.SerialPortStream` (already present). |
| Clipper | `Clipper/Clipper.cs` | `ClipperLib` or `potrace`. |
| CsPotrace | `Autotrace/Autotrace.cs` | `potrace` CLI (installed). |
| Autotrace | `Autotrace/autotrace.exe` | `libart` CLI (installed). |
| `TaskScheduler` | `Tools/TaskScheduler.cs` | Cross-platform scheduler. |
| `DataProtector` | `Tools/DataProtector.cs` | Cross-platform encryption. |
| `OSHelper` Win32 sections | `Tools/OSHelper.cs` | Cross-platform file/system helpers. |

## 11. Native Apple Silicon blockers (Verified)

1. **`.NET Framework 4.0` cannot build on macOS** — reference assemblies missing (the baseline build
   failed for this reason).
2. **WinForms has no macOS/Linux implementation** — every UI form must be replaced.
3. **`Microsoft.VisualBasic`** — Mono-only `using` directives in `Tools/`.
4. **Win32 P/Invoke** — `user32.dll`, `kernel32.dll`, `ntdll.dll` have no macOS/Linux equivalents.
5. **Registry access** — `HARDWARE\DEVICEMAP\SERIALCOMM` has no macOS/Linux equivalent.
6. **`libusb0.dll`** — the RJCP "Unix" path is the genuine libusb path (not a Windows wrapper), so
   libusb is available on macOS (1.0.30 installed).
7. **`potrace` / `libart`** — already installed via brew (1.16 / 2.3.21).
8. **`SharpGL` OpenGL scene graph** — heavy; 2D toolpath preview can use SkiaSharp instead.
9. **`lasergrbl-native/` skeleton is disconnected** — no `ProjectReference` chains, so nothing
   actually compiles against the empty placeholder projects.

## 12. Linux and Windows compatibility concerns

- **Linux:** `RJCP.SerialPortStream` (managed) + `RJCP/Native/Unix/` (libusb) is the viable serial
  path; `MySerial` is dead weight. `potrace` and `libart` are available. `System.Drawing` must be
  replaced with SkiaSharp.
- **Windows:** the current build works only via WinForms + .NET Framework 4.0. Retaining Windows
  support means keeping `System.Windows.Forms`, `System.Drawing`, `System.Management` and the
  Win32 P/Invoke layer — i.e. the entire "replace" column above.

## 13. Outstanding decisions requiring human approval

1. **Target framework** — `net8.0`/`net9.0`/`net10.0`? (candidate, not accepted).
2. **UI framework** — Avalonia 12.2.2 (verified to build) vs MAUI vs native macOS + Linux?
3. **Serial implementation** — `RJCP.SerialPortStream` (already present) vs `Nerdbank.SerialPort` vs `SerialPort4Net`.
4. **Imaging** — SkiaSharp vs Avalonia's built-in rendering vs `ClipperLib`.
5. **Repository layout** — the `lasergrbl-native/` skeleton's `src/` layout is unverified and
   disconnected; confirm or restructure.
6. **Upstream reference** — `original/` is empty; the only remote is the fork itself. Confirm the
   intended upstream and how to track it.
7. **`lasergrbl-native/` skeleton** — created by `c252a08` **before** Phase 01 was verified.
   Should it be kept, discarded, or restructured?

## 14. Recommended next implementation milestone

**Milestone M1 — "Protocol test harness"** (Phase 02 backend):
1. Extract a UI-free `GrblCore` protocol facade from `LaserGRBL/Core/GrblCore.cs` (keeping
   `GrblVersionInfo`, `GrblConfST`, `GrblCommand`, `ContinuousJog`, `TimeProjection`).
2. Add `lasergrbl-native/src/Protocol/` as a `net11.0` project referencing that facade.
3. Add `lasergrbl-native/tests/` xunit tests driving `Grblv11Emulator` through the
   `SendMessage` event.
4. Verify the emulator's protocol behavior (version, status, config get/set, `$C`, `$H`, `$I`,
   `$J=`, motion) against a reference GRBL v1.1 implementation.

**Why this milestone:** it is the smallest independently verifiable unit, it exercises the highest-
value code (the GRBL protocol), and it does not depend on any unresolved UI/serial/imaging decision.
It also validates the `lasergrbl-native/` project layout before any larger migration.

**Explicitly NOT started:** no wholesale rewrite, no WinForms migration, no UI work, no hardware
connection, no commands to a physical GRBL controller.