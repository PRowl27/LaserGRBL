# Original agent instructions (reference only)

Preserved from the supplied file. Not authoritative over root AGENTS.md.

---

# LaserGRBL Native Port — Agent Instructions

This file is the persistent instructions for the porting effort. Read it before writing
any code. It exists so that a new agent session does not have to rediscover the
architecture, the decisions, and the state of the migration.

---

# 1. What this repository is

`LaserGRBL` is a Windows GUI for [GRBL](https://github.com/gnea/grbl) — a laser
cutting / engraving controller. It is .NET Framework 4.0 + WinForms, built with
`ToolsVersion="4.0"`.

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

---

# 2. Goal

Port LaserGRBL to native **macOS (Apple Silicon) and Linux**, with **Windows kept as a
supported build** where feasible. The port must be a *maintainable fork*, not a rewrite
in the making: every architectural decision is documented, the original upstream source is
preserved untouched, and each milestone is independently verifiable.

**Definition of success for v0.1:**

1. Launch natively on macOS and Linux.
2. Detect a Genmitsu / GRBL v1.1 machine.
3. Connect to GRBL.
4. Load one of the existing `.nc` files.
5. Display its toolpath.
6. Execute it with verified pause and stop functionality.

---

# 3. Repository layout

```
lasergrbl-native/
├── original/                  # Unmodified upstream reference (git submodule)
├── src/
│   ├── Core/                   # Portable business logic (no platform code)
│   ├── Protocol/               # GRBL protocol + G-code parsing
│   ├── Serial/                 # Cross-platform serial abstraction
│   ├── Imaging/                # Image processing (raster → G-code, vectorization)
│   └── Desktop/                # Avalonia frontend (XAML + code-behind)
├── tests/
├── docs/
│   ├── ARCHITECTURE.md
│   ├── MIGRATION.md
│   └── COMPATIBILITY.md
└── AGENTS.md                  # This file
```

**Rules:**

- `original/` is never modified. The port is a *new* tree.
- Small commits after each working milestone.
- A running migration checklist (`docs/MIGRATION.md`) that is updated as work proceeds.
- Automated build verification.
- Documented architectural decisions.

---

# 4. Build environment (step 0 — do this first)

The current environment is **macOS ARM64 with no .NET SDK installed**. Before the first
agent session can do anything, install:

```bash
brew install dotnet
dotnet dev-capture --install  # or: dotnet install dotnet-sdk:8.0
```

Then verify:

```bash
dotnet --list-sdks
dotnet --info
```

Target framework: **`net8.0`** (safe on macOS 15 and Linux; `net9.0`/`net10.0` may be
available but keep the target conservative so the Windows build stays compatible).

Also required: `libusb-1.0` (for serial on macOS/Linux), `libpotrace` (for the
vectorizer), and `libart`/`autotrace` (for Hershey autotracing) — or the C#
alternatives listed in §5.

---

# 5. Dependency compatibility matrix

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

---

# 6. Serial abstraction

The GRBL protocol layer (`Protocol/`) is platform-independent and should be preserved.
The serial driver underneath it is platform-specific. Build a clean abstraction:

```
interface IGrblSerial
{
    event EventHandler DataReceived;
    event EventHandler ErrorReceived;
    void Open(string portName);
    void Close();
    void Write(string command);
    void Write(byte[] bytes);
    void SetBaudRate(int baud);
    string ReadLine(int timeout);
    bool IsConnected { get; }
}
```

Implementations:

- `SerialPort4Net` (`SerialPort4Net.SerialPort`) — cross-platform, uses `System.IO.Ports`
  on Windows/Linux and `libserial` on Unix.
- `Nerdbank.Serial` (`Nerdbank.Serial.SerialPort`) — libusb on Windows/Linux, libserial
  on macOS/Linux.
- `SerialPort` (System.IO.Ports) for Windows.

Recommendation: use `SerialPort4Net` for simplicity, or `Nerdbank.Serial` for a lighter
dependency footprint. Either way, keep the interface stable so the protocol layer never
touches platform code.

---

# 7. Migration strategy

**Do not** attempt a wholesale rewrite. Work in ordered, independently verifiable
milestones (see §8). Each milestone has a clear deliverable and a verification step.

**Phase 1 — Proof of concept (2–4 hours):**

- Native ARM64 compilation.
- Basic Avalonia window.
- Connect to GRBL.
- Send manual commands.
- Read machine status.

**Phase 2 — Minimum usable application (1–2 days):**

- Open existing `.nc` files.
- Preview toolpaths.
- Jogging and homing.
- Stream G-code.
- Pause, resume and stop.
- Set origin.

**Phase 3 — Useful daily driver (3–7 days):**

- Raster image conversion.
- SVG import.
- Laser power controls.
- Speed overrides.
- Settings persistence.
- Custom buttons.

**Phase 4 — Complete native fork (1–3 weeks):**

- Most original functionality.
- macOS application bundle.
- Windows and Linux builds.
- Automated tests.
- Packaging and distribution.

---

# 8. First agent prompt (bounded, high-value)

Use this as the first prompt. It is deliberately bounded: a specific deliverable, explicit
constraints, and a hard stop before any wholesale rewrite.

```
Mission: Perform a technical feasibility audit for porting the open-source LaserGRBL
application to modern .NET and Avalonia, targeting native macOS ARM64, Linux and
Windows.

Repository: /Users/parker/Documents/git/LaserGRBL  (original/ is the untouched upstream reference)

Constraints:
- Preserve original GRBL communication behavior wherever possible.
- Do not rewrite working algorithms unnecessarily.
- Maintain compatibility with existing G-code files.
- Target native Apple Silicon rather than Rosetta or Wine.
- Design for cross-platform compatibility from the beginning.
- Do not send motion or laser activation commands to physical hardware.
- Make no destructive changes to the original upstream source.

Tasks:
1. Clone and inspect the repository.
2. Identify target frameworks, project types and build requirements.
3. Inventory all managed and native dependencies.
4. Locate Windows-specific API calls, WinForms controls, registry access and native DLL imports.
5. Identify reusable G-code processing, GRBL protocol, image processing and job-management code.
6. Identify dependencies that are incompatible with macOS ARM64.
7. Attempt to compile the unmodified project and capture errors.
8. Evaluate modern cross-platform replacements.
9. Recommend an incremental migration architecture.
10. Estimate effort by subsystem.

Deliverable: docs/PORTING_AUDIT.md containing:
- Current architecture
- Dependency compatibility matrix
- Reusable components
- Components requiring modification
- Components requiring replacement
- Potential blockers
- Proposed project structure
- Ordered implementation milestones
- Build and testing strategy

Do not begin a wholesale rewrite. Make only changes necessary to validate technical
feasibility, and document each one.
```

---

# 9. How to run this as an agentic project

Do **not** give a coding agent one enormous prompt saying "Port LaserGRBL to macOS."
That encourages hundreds of uncontrolled changes. Instead, use small, independently
verifiable milestones (§7) and update `agents.md` after each one.

**Session loop:**

1. Read `agents.md` and `docs/MIGRATION.md`.
2. Work on the next milestone in §7.
3. Verify the milestone (see §10).
4. Commit.
5. Update `docs/MIGRATION.md` and `agents.md`.
6. Move to the next milestone.

**Do not** re-do steps 1–2 in a new session without updating the docs first.

---

# 10. Verification strategy

**Test without hardware.** The repo already contains `GrblEmulator/` with
`Grblv11Emulator` and `WebsocketEmulator` — an in-process GRBL v1.1 emulator. Use it
for every protocol test.

**Automated tests to build:**

- G-code parser tests.
- GRBL protocol tests.
- Mock serial devices.
- Buffer management tests.
- Connection and reconnection tests.
- Feed-hold tests.
- Error handling tests.
- Image conversion regression tests.
- Coordinate transformation tests.
- Platform-specific build pipelines.

**Platform builds:**

- `dotnet build` on macOS (ARM64) and Linux (x64).
- `dotnet build` on Windows (where possible).

**Verification checklist per milestone:**

- [ ] Builds on macOS ARM64.
- [ ] Builds on Linux x64.
- [ ] Connects to the emulator.
- [ ] Sends manual commands.
- [ ] Reads machine status.
- [ ] No regressions in previously verified behavior.

---

# 11. Risk register

| Risk | Mitigation |
|---|---|
| Unexpected native library incompatibilities | Use C# ports (`ClipperLib`) or cross-platform bindings (`libpotrace`, `libserial`) rather than native binaries. |
| Hardware access | Test against the emulator first; physical testing is a separate, human-gated step. |
| Generated code not preserving original behavior | Verify against the emulator and against real G-code files; keep `original/` as the reference. |
| Testing machine-control commands safely | No motion or laser activation commands to physical hardware. |
| Final reliability and polish | Edge cases and user experience; defer to Phase 4. |

---

# 12. Success criteria

A milestone is complete when:

1. It builds on macOS ARM64 and Linux x64.
2. It is verified against the GRBL emulator.
3. It does not regress previously verified behavior.
4. It is documented in `docs/MIGRATION.md`.
5. It is committed.

**A milestone is not complete because the code was written.** It is complete because it
builds, is verified, and is documented.