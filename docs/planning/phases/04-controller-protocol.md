# Phase 04 — Controller protocol

**Status:** pending. **Needs:** 02C.

## Objective

`Protocol` understands every answer of GRBL 1.1, keeps the controller's state, and can send single commands. It is proved with
recorded text and with the simulated GRBL.

**Out of scope:** sending jobs (05), real ports (06), user interface, GRBL 0.9, vendor dialects.

## Decisions

- **Three separate steps:** bytes → lines, line → typed answer, answer → state. The original does all three in one method
  (`ManageReceivedLine`, `Core/GrblCore.cs:2237`).
- **The connection is a `System.IO.Stream`.** Serial port, simulated GRBL and tests all are one. No interface of our own is
  needed, and `Protocol` needs no reference to `Serial`.
- **Only a line that is exactly `ok` counts as ok.** The original accepts any text containing "ok".
- **No invented answers.** After 10 s without movement the original treats all pending commands as answered. The port
  reports that the controller does not respond.
- **Older than 1.1, or an unknown greeting: connected, but jobs and movement are refused,** with the greeting shown.
- **Restart on connect:** kept from the original, but only if no greeting arrives by itself. See *Connecting*.

## Files, in `src/Protocol/`

| File | Contents |
|---|---|
| `GrblResponse.cs` | The answer types |
| `GrblResponseParser.cs` | `static GrblResponse Parse(string line)`. Never throws. |
| `ControllerState.cs` | Immutable `record`, and `Apply(GrblResponse)` that returns a new one |
| `GrblSettings.cs` | The `$n=value` values and typed access |
| `GrblTexts.cs` | Descriptions of errors, alarms and settings. `Error` and its table exist since Phase 03. |
| `GrblConnection.cs` | Reading, status queries, sending |
| `CSV/` | Unchanged copies of `alarm_codes.csv`, `error_codes.csv` and `setting_codes.v1.1.csv` from `LaserGRBL/CSV/`, embedded |

`Protocol` references `Core`. Tests go in `tests/Protocol.Tests/`.

## Answers

| Line | Type | Notes |
|---|---|---|
| `ok` | `Ok` | |
| `error:22` | `Error(22)` | Also `error: text` of old versions: number 0 and the text |
| `ALARM:3` | `Alarm(3)` | |
| `<Idle|MPos:0.000,0.000,0.000|FS:0,0|WCO:1.000,2.000,0.000>` | `Status` | See below |
| `Grbl 1.1h ['$' for help]` | `Greeting("1.1h", major, minor, letter)` | Pattern `^Grbl (\d+)\.(\d+)(\w)?` |
| `$110=500.000` | `Setting(110, "500.000")` | Keep the text. Some makers add a description in parentheses: cut it off. |
| `[VER:1.1h.20190830:]` | `Version(text)` | |
| `[OPT:V,15,128]` | `Options("V", 15, 128)` | Letters, planner blocks, receive buffer. Extra fields are ignored. |
| `[GC:G0 G54 G17 G21 G90 G94 M5 M9 T0 F0 S0]` | `ParserState(words)` | |
| `[G54:0.000,0.000,0.000]`, also `G55`–`G59`, `G28`, `G30`, `G92`, `TLO`, `PRB` | `Offset(name, x, y, z)` | `TLO` has one value; `PRB` ends in `:0` or `:1` |
| `[MSG:Caution: Unlocked]` | `Message(text)` | |
| `[HLP:…]`, `[echo:…]`, `>G0X0:ok`, anything else | `Unknown(line)` | `>…:ok` is a startup line, **not** an ok |
| empty | `Empty` | |

**Status fields,** in any order, all optional except the state:

- State: `Idle, Run, Hold, Jog, Alarm, Door, Check, Home, Sleep`, with an optional sub-state: `Hold:0` means standing still,
  `Hold:1` still slowing down; `Door:0` to `Door:3`. Keep it. The original throws it away. Another word gives state `Unknown`
  with the text.
- `MPos` or `WPos` (depends on `$10`), `WCO`, `Bf:blocks,bytes`, `FS:feed,power` or `F:feed`, `Ov:feed,rapid,power`,
  `Pn:letters`, `A:letters`, `Ln:n`. Ignore other fields.
- Numbers use a decimal point, whatever the system language. Accept 2 to 6 axes and use the first three.

## State

```csharp
public sealed record ControllerState(
    ConnectionPhase Phase,          // Disconnected, Connecting, Ready, NotResponding, Failed
    MachineState Machine, int? SubState,
    Vector3m MachinePosition, Vector3m WorkOffset, Vector3m WorkPosition,
    decimal Feed, decimal Power, int FeedOverride, int RapidOverride, int PowerOverride,
    string Pins, int? AlarmCode, string? Version, int ReceiveBuffer, GrblSettings Settings, DateTimeOffset? LastStatus);
```

- GRBL sends `WCO` and `Ov` only now and then. Keep the last value.
- `WorkPosition = MachinePosition - WorkOffset`. If the status has `WPos`, calculate the machine position instead.
- **`$13=1` makes GRBL report in inches.** Then multiply positions, offsets and feed by 25.4. The original does not.
- A greeting resets machine state, alarm, overrides and offset; settings stay.
- `ReceiveBuffer` is 128 until `[OPT:…]` says otherwise. Ignore values below 64 and above 1,024.
- `GrblSettings`: `LaserMode` (`$32`), `MaxPower` (`$30`), `HomingEnabled` (`$22`), `SoftLimits` (`$20`), `MaxRateX/Y`
  (`$110/$111`), `TravelX/Y` (`$130/$131`), `AccelerationX/Y` (`$120/$121`), `ReportsInches` (`$13`). Each is nullable:
  **unknown is not the same as a default value.**

## Connection

```csharp
public sealed class GrblConnection : IDisposable
{
    public GrblConnection(Stream stream, TimeProvider time);
    public ControllerState State { get; }
    public event Action<ControllerState>? StateChanged;
    public event Action<TrafficLine>? Traffic;                 // everything sent and received, for the log
    public Task ConnectAsync(CancellationToken cancel);
    public Task<GrblResponse> SendAsync(string line, TimeSpan timeout);   // completes with Ok or Error
    public void SendRealtime(byte command);
}
```

**Threads.** One background thread reads with blocking `Stream.Read`. One timer sends `?`. One lock protects the list of
pending commands and the state. Events are raised **after** leaving the lock, on the thread that caused them; the user
interface moves them to its own thread.

**Writing** happens directly, under a second lock used only for writing. This cannot block for long, because never more than
127 bytes are unanswered. Real-time bytes are one byte, not followed by a newline, not counted and not answered.

**Counting:** a command is sent only if the unanswered bytes, including its newline, stay at or below `ReceiveBuffer - 1`.
Each `ok` or `error` belongs to the oldest pending command. An answer without a pending command is logged as an anomaly.
**After `$n=value` nothing else is sent until its answer,** because GRBL stops listening while it writes to its memory.

**Status query:** `?` every 200 ms. Never wait for the answer to a particular `?`: in a test, 1 of 100 was not answered. After
5 s without any status while connected: `NotResponding`. The next status ends it. Do not raise it while `$H` or a `$n=value` is
unanswered: GRBL sends no status then (source).

**Connecting:**

1. Wait up to 2 s for a greeting. Many boards restart when the port is opened, and ignore everything until they have started.
2. None: send reset (`0x18`) and wait up to 2 s. Repeat up to 4 times. Then fail with a clear message.
3. Wait 500 ms, and until 100 ms pass without a new line. Then send `$I`, `$$`, `$G`, `$#` one after another, 10 s each.
4. `error:8` on any of them means that the machine is moving: go on without that information.
5. `Ready`. If GRBL is in Alarm, it stays there. The port never sends `$X` or `$H` by itself.

**Unexpected greeting while Ready:** the controller restarted. Fail all pending commands with `ControllerRestarted`, apply the
greeting, and raise the state change. The same for a stream that ends or throws: pending commands fail, `Phase` is
`Disconnected`.

**Dispose** closes the stream; the reader's exception is expected then and is not reported (run: closing a serial port with a
waiting read took 2 ms).

## Steps

1. Copy the CSV files; `GrblTexts` with tests. An unknown number gives "Error 99", not an exception.
2. Answer types and parser with a theory test per row above.
3. State and settings.
4. `ScriptedController` in the tests: a `Stream` that answers from a table and records what it receives, with a
   `FakeTimeProvider` written by hand (about 30 lines). No real waiting in these tests.
5. `GrblConnection`, first against `ScriptedController`.
6. `SimulatedGrblProcess` in the tests: starts `grbl_sim.exe -n -t 20 -s step.out -b block.out` in a new empty folder and
   presents its input and output as one `Stream`. Only this process may be the "controller" in tests.
7. Tests against the simulated GRBL. Skip them with a clear message if it was not built, and **report them as skipped.**
   In the workflow, build it on macOS and Linux.
8. Documents. Mark the original's emulator as replaced.

## Tests

- Every row of the answer table, plus: truncated lines, `<>`, `<Idle`, `error:`, `ALARM:`, 10,000 random strings. None may
  throw. All pass with the language set to `it-IT` and `tr-TR`.
- Bytes split at every possible place, and lines ending in `\r\n` or `\n`.
- `WCO` in one status and missing in the next: the work position stays right. `$13=1`: `MPos:1.000` is 25.4 mm.
- Startup line `>G0X0:ok` does not answer a pending command.
- No greeting, then one after the second reset: connected. Never one: fails after 10 s of simulated time.
- 200 commands queued at once: unanswered bytes never exceed 127. **The simulated GRBL never loses bytes when its buffer
  overflows, so `ScriptedController` must check this limit itself.**
- Restart, end of stream and an exception while commands wait: every waiting `SendAsync` finishes.
- Simulated GRBL: connect and read all settings; `G0 X10` ends at X10; `G1 X10` without feed gives `Error(22)`; after
  `G92 X5` the work position is 5; `$X` after an alarm works.

## Acceptance criteria

- [ ] All tests pass; the ones against the simulated GRBL were really run on macOS.
- [ ] `Protocol` refers to no UI, no serial library and no `Console`.
- [ ] If the project owner supplied the output of their controller, it is a test fixture.

## Traps

- `ALARM` state survives a reset. `$X` or homing ends it.
- `$$`, `$I`, `$G` and `$#` give `error:8` while moving.
- GRBL reports `Idle` during a pause made with `G4`.
- The simulator needs its folder to be writable and leaves files there. Delete the folder afterwards, and stop the process
  by its own handle.
