# Risk register

**Status: Verified by inspection on macOS ARM64 (dotnet 11.0.101).** Supersedes the "Unverified /
Open" statuses below, which were carried over from the prior audit and are not independently
verified.

| Risk | Current mitigation | Status | Evidence |
|---|---|---|---|
| **Baseline build cannot run on macOS** | — | **Confirmed blocker** | `dotnet build LaserGRBL/LaserGRBL.csproj -v minimal` → `Build FAILED.` `error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found.` |
| **WinForms has no macOS/Linux implementation** | — | **Confirmed blocker** | `System.Windows.Forms` referenced throughout `LaserGRBL/`; no cross-platform equivalent in .NET 10/11. |
| **`.NET Framework 4.0` target** | — | **Confirmed blocker** | `TargetFrameworkVersion="v4.0"` in `LaserGRBL/LaserGRBL.csproj`. |
| **Win32 P/Invoke layer** | Split by `#if` platform | **Open** | `Tools/WinAPI.cs`, `Tools/OSHelper.cs`, `Tools/HiResTimer.cs`, `Tools/TaskScheduler.cs`, `UserControls/ThemeMgr.cs`, `UserControls/FlatComboBox.cs`, `RJCP/Native/WinNativeSerial.cs`. |
| **Registry access (`HARDWARE\DEVICEMAP\SERIALCOMM`)** | Cross-platform device enumeration | **Open** | `ComWrapper/MySerial/SerialPort.cs:564`, `RJCP/Native/WinNativeSerial.cs:92,120,152,176,186`, `Tools/OSHelper.cs:960`. |
| **`Microsoft.VisualBasic` (Mono-only) `using`** | Remove dead weight | **Confirmed fixable** | `Tools/HiResTimer.cs:12`, `Tools/Serializer.cs:7`. No VB-specific constructs found. |
| **`System.Drawing`** | SkiaSharp | **Open** | `Tools/Graph.cs`, `Tools/DoubleBufferBmp.cs`, `SharpGL/`, `EmulatorUI.cs`. |
| **`System.Management`** | Replace — likely only used for machine detection | **Open** | Referenced in `LaserGRBL.csproj`; no direct usage found in source. |
| **`MySerialPort` (WinForms serial)** | `RJCP.SerialPortStream` | **Open** | `ComWrapper/MySerial/SerialPort.cs` — Windows-only. |
| **`SharpGL` OpenGL scene graph** | SkiaSharp / Avalonia rendering | **Open** | `SharpGL/` — heavy, deferred. |
| **`Clipper` native C++** | `ClipperLib` or `potrace` | **Open** | `Clipper/Clipper.cs`. |
| **`CsPotrace`** | `potrace` CLI (installed, 1.16) | **Open** | `Autotrace/Autotrace.cs`. |
| **`Autotrace` (Hershey, `autotrace.exe`)** | `libart` CLI (installed, 2.3.21) | **Open** | `Autotrace/autotrace.exe`. |
| **`TaskScheduler` (Windows Task Scheduler)** | Cross-platform scheduler | **Open** | `Tools/TaskScheduler.cs`. |
| **`DataProtector` (DP API)** | Cross-platform file encryption | **Open** | `Tools/DataProtector.cs`. |
| **`OSHelper` Win32 sections** | Cross-platform file/system helpers | **Open** | `Tools/OSHelper.cs`. |
| **`HiResTimer` QPC drift** | Cross-platform high-resolution timer | **Open** | `Tools/HiResTimer.cs` — QPC frequency correction logic. |
| **Upstream divergence** | Preserve reference and document changes; prefer small migrations | **Open** | `original/` is empty; only remote is the fork itself. |
| **Protocol behavior regression** | Existing emulator, mocks and regression tests after verification | **Open** | `GrblEmulator/Grblv11Emulator.cs`. |
| **Physical machine safety** | Hardware isolation and human-gated validation | **Open** | No hardware connected; no commands sent to physical GRBL. |
| **Cross-platform build mismatch** | Separate build, launch and runtime verification | **Open** | Baseline build fails on macOS. |
| **Legacy UI coupling** | Audit source boundaries before choosing migration sequence | **Confirmed** | `GrblCore` constructor takes `Control`, `PreviewForm`, `JogForm`; directly instantiates UI forms. |
| **Dependency or licensing issues** | Verify packages, binaries, attribution and distribution requirements | **Open** | `WebSocketSharp` is referenced implicitly; not vendored in the repo. |
| **Agent overwriting user work** | Git status checks, focused branches and explicit approval for destructive actions | **Open** | Only `PROMPT.md` is modified; `lasergrbl-native/` is pre-existing. |
| **`lasergrbl-native/` skeleton disconnected** | — | **Confirmed** | `Desktop.csproj` has no `ProjectReference` to `Core`/`Protocol`/`Serial`/`Imaging`. |
| **Test project is a placeholder** | — | **Confirmed** | `LaserGRBL.Tests/LaserGRBL.Tests.csproj` targets `netcoreapp3.1` with `UseWindowsForms=true` and `ProjectReferences` the WinForms project; not referenced from `LaserGRBL.sln`. |

## Notes

- **Confirmed fixable**: the `Microsoft.VisualBasic` `using` directives in `Tools/HiResTimer.cs` and
  `Tools/Serializer.cs` are dead weight — no VB-specific constructs are used, so removing them makes
  both files portable.
- **Confirmed**: the baseline build fails on macOS due to missing .NET Framework 4.0 reference
  assemblies. This is a hard blocker for building the unmodified source.
- **Confirmed**: the `lasergrbl-native/` skeleton is disconnected — no `ProjectReference` chains.
- **Open**: all remaining risks are unverified and require investigation in Phase 02.