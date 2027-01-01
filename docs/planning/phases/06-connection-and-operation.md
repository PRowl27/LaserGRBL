# Phase 06 — Connection and operation

**Status:** pending. **Needs:** 03 and 05.

## Objective

The window can connect to a controller, move it, set the origin, frame and run a job, and it remembers settings. Everything is
tried against the simulated GRBL.

**Out of scope:** live overrides, custom buttons, focus and blink, WiFi, changing controller settings in a table.

**Safety:** implementing sessions never open a real port. Listing port names is allowed. Automated tests may only open the
virtual terminal that they created themselves.

## Decisions

- **R4, R10 and R11** of the [roadmap](../ROADMAP.md#decisions), accepted on 2027-01-01.
- **Connecting is always a click.** No automatic connection and no trying of ports.
- **Simulation is visible.** `--simulate <path to grbl_sim.exe>` connects the window to the simulator and shows a permanent
  "SIMULATION" banner. It is for development only and is not shipped with the simulator.
- **Every machine action has one condition in one place:** `MachineActions`, with `CanX` and the reason why not.

## Serial port (`src/Serial/`)

`Serial` contains only this and references `System.IO.Ports` 11.0.1:

```csharp
public static class SerialPorts
{
    public static IReadOnlyList<SerialPortName> List();
    public static Stream Open(string name, int baudRate);   // disposing the stream closes the port
}
public sealed record SerialPortName(string Path, string Display);
```

- **Settings:** 8 data bits, no parity, 1 stop bit, no handshake, write timeout 1 s, no read timeout. Leave `DtrEnable` and
  `RtsEnable` alone: they are off by default, like in the original, and setting or reading them throws an `IOException` on a
  virtual terminal (run). Discard both buffers after opening.
- **Reading:** the connection's thread uses the blocking `BaseStream.Read`. `Close()` from another thread ends it with an
  `ObjectDisposedException` within 2 ms (run). The returned stream wraps `BaseStream` and closes the `SerialPort` once.
- **List on macOS:** files `/dev/cu.*`, without `Bluetooth`, `debug-console` and `wlan-debug`. Never `/dev/tty.*`: opening those can
  wait forever. **Linux:** `/dev/ttyUSB*`, `/dev/ttyACM*`, and names in `/dev/serial/by-id/` for display. **Windows:**
  `SerialPort.GetPortNames()`.
- **Baud rates:** 115200 by default; 9600, 19200, 38400, 57600, 230400, 250000, 460800, 921600.
- **Errors in words:** not found; in use by another program; no permission. On Linux, add for the last one: "Add your user to the
  dialout group and log in again."

*Assumption to check in v0.1:* opening the port restarts some boards. The connection procedure of 04 allows for both.

## Machine actions

Every action except Stop jogging, Pause, Stop and Reset also needs: `Ready`, `Supported`, no overdue command, and a known `$13` (all from 04).

| Action | Sends | Allowed when |
|---|---|---|
| Jog | `$J=G91G21X10F1000`; axes that move only | `Idle` or `Jog`, no job |
| Jog to a point (double click, setting off by default) | `$J=G90G21X…Y…F…` | same |
| Stop jogging | `0x85` | always |
| Set origin | `G92 X0 Y0 Z0`, as the original | `Idle`, no job |
| Go to origin | `$J=G90G21X0Y0F…` | `Idle`, no job |
| Frame, laser off | `M5S0`, then five `$J=G90G21…` moves: the corners, starting bottom left, and back to it | `Idle`, frame known |
| Frame, laser at 3% | See below | Start checks of 05 pass |
| Home | `$H` | `$22=1`, `Idle` or `Alarm`, no job. Wait for the answer up to 120 s. |
| Unlock | `$X`, after a question that says the position may be wrong | `Alarm` |
| Turn on laser mode | `$32=1`, after a question that explains it | `Idle`, no job, `$32` known and 0 |
| Pause, Resume, Stop, Reset | Phase 05 | as there |

- **Jog steps:** 0.1, 0.5, 1, 5, 10, 50, 100, 200 mm, default 10. **Speed:** default 1000 mm/min, limited to `$110`/`$111`.
- One click is one step. While moving, at most two jogs may wait. Losing window focus while jogging sends `0x85`.
- **The frame is the drawn range** (`Range.DrawingRange`) in work coordinates. If nothing is drawn, the moving range. Refuse if
  `PositionIsUncertain`. Warn if the frame is larger than the table.
- **Laser frame:** a program run by `JobRunner`, so that Pause and Stop work. With `P = $31 + ($30 - $31) * 3 / 100`, rounded down, at least 1 (see *Power in percent* in 05):
  `G0 X[left] Y[bottom]` / `M4 S[P]` / `G1 Y[top] F1000` / `G1 X[right]` / `G1 Y[bottom]` / `G1 X[left]` / `M5`. The original uses `M3`.
  Before the first use in a session, show: "The laser will be on at 3%. Wear your goggles."

## Window

- **Top:** port, baud rate, Connect or Disconnect, controller version.
- **Controller not supported or not recognized:** the message of 04 stays visible, with the greeting. Machine actions are disabled with this
  reason. **A command without an answer:** "The controller has not answered …. It may still carry it out." with the button Reset.
- **State:** the words of the original with its colors: Alarm white on red; Hold and Door black on orange; Run, Jog and Check on
  light green. Always the word too, never only a color. Alarm and error with number and text.
- **Position:** work position in large digits, machine position smaller, 3 decimals, speed and power.
- **Job:** Start, Pause/Resume, Stop, Reset; progress bar; lines done; time passed and remaining. **Stop is always visible and
  enabled while connected.** Shortcut for Stop: Escape. No shortcut starts a job.
- **Start dialog:** file, size, time, warnings, and the text "Check that the laser area is clear and that you are wearing goggles".
  Start is not the preselected button. This replaces the original's 5-second countdown.
- **Position may be wrong** (`PositionDoubtful`, 05): a warning next to the position, visible until the origin is set or the machine is homed.
- **Move:** arrow buttons with diagonals, step, speed, origin, frame, home.
- **View:** a cross at the work position; the carried-out part of the path in another color, updated at most 5 times per second
  through `ToolpathPiece.Command`. Draw both on top of the finished bitmap, not into it.
- **Console** (closed by default): traffic log of the last 5,000 lines, hiding status queries, and a field for one command.
  Sending is possible only without a job. Spaces and line ends around the text are removed, a tab becomes a space, and nothing is sent for an
  empty field. Text with several lines is refused, not split. What an unsupported controller accepts is in 04. `$n=value`, `$RST=` and `$SLP` need a confirmation.
- **Controller settings:** read-only table with number, value, name and unit from the CSV table.
- **First start:** the original's legal disclaimer, `LegalDisclaimer` in `LaserGRBL/`. Copy its text exactly. Declining closes
  the application.
- **Closing or disconnecting during a job:** ask "Stop the job and close?" The default is to keep running. On yes, run the stop
  sequence and wait for its end.

## Keeping the computer awake

From Start to a final phase. If it fails, the job still runs, with a warning.

- **macOS:** `IOPMAssertionCreateWithName` from `/System/Library/Frameworks/IOKit.framework/IOKit`, type
  `PreventUserIdleSystemSleep`, level 255; release with `IOPMAssertionRelease` (run). It does not prevent sleep when the lid is
  closed: say so in the user guide.
- **Linux:** start `systemd-inhibit --what=idle:sleep --who=LaserGRBL --why="Laser job" cat` and close its input at the end. Not tested.
- **Windows:** `SetThreadExecutionState`, in 09.

## Settings

One JSON file with `System.Text.Json`: `settings.json` in `LaserGRBL-native` under
`Environment.GetFolderPath(SpecialFolder.ApplicationData)`. On macOS this is `~/Library/Application Support`.

```json
{ "version": 1, "port": "/dev/cu.usbserial-1", "baudRate": 115200, "jogStep": 10, "jogSpeed": 1000,
  "clickToMove": false, "lastFolder": null, "window": { "x": 0, "y": 0, "width": 1200, "height": 800 }, "disclaimerAccepted": "2026-12-31" }
```

**The application writes this file,** when the user changes something in the window. Nobody has to edit it by hand. It is indented so that
it can be read and repaired. Comments are not kept, because the application rewrites the whole file.

Write to a temporary file and rename it. An unreadable file is renamed to `settings.bad.json`, with a message, and defaults are used.
Ignore unknown fields. If a newer version wrote it, do not overwrite it. The path is a parameter so that tests never touch the
real one.

**Traffic log:** `logs/` next to it, one file per connection, the original's line format
(`{count:00000}\t{ms:00000000}\t{direction}\t{line}`), the newest 10 files, at most 20 MB each.

## Steps

1. `SerialPorts`, with a virtual terminal test on macOS and Linux (`openpty`; skip on Windows).
2. Settings and log. 3. `MachineActions` with a test per row of the table. 4. View models for connection, state, job, jog.
5. Window. 6. Position and progress in the view. 7. Keep awake. 8. `--simulate` and headless window tests.
9. The project owner tries the window in simulation (list below). 10. Documents.

## Tests

- `MachineActions`: for every action, every machine state and with or without a job: allowed or not, and the exact bytes.
- Frame of `sailfish_point.nc`: corners X −10.8, Y −14.9, X 10.8, Y 10.7. With `$30=1000` and `$31=0` the power is `S30`; with `$31=100` it is `S127`.
- Virtual terminal: connect to a scripted controller at its other end, 1,000 lines, close while reading, other end closed.
- Settings: round trip; broken file; newer version; folder missing; system language `it-IT`.
- Headless window with the simulated GRBL: connect, open the sample, start, pause, resume, wait for the end; the same with Stop;
  close during a job.
- Escape calls Stop, also while a text field has the focus.

## Check by the project owner, in simulation

Start with `--simulate`. Connect; jog in 8 directions; set the origin; frame; run the sample; pause and resume; stop; read the
position; close during a job; start again and see that settings were kept.

## Acceptance criteria

- [ ] All tests pass on macOS; Linux from the automatic tests or reported as not run.
- [ ] The project owner has completed the check above.
- [ ] No real port was opened, and the report says so.
- [x] R4, R10 and R11 are recorded as accepted or changed.
