# Phase 04 — Controller protocol

**Status:** implemented and tested on macOS on 2027-01-01. Open: the simulated GRBL on Linux, and the text of the project owner's controller;
see *Result*. **Needs:** 02C. **Revised 2027-01-01:** command lifecycle, compatibility, line validation, inches and the
simulator. The choices that go beyond the earlier plan are R14 and R15 in the [roadmap](../ROADMAP.md#decisions), accepted on
2027-01-01.

**Open before the end of this phase:** the simulated GRBL has never been built or run on Linux. See *Simulated GRBL* below.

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
- **Older than 1.1, or an unknown greeting: connected, but jobs and movement are refused,** with the greeting shown. *Compatibility*
  below defines this exactly.
- **A command that was sent keeps its place until GRBL answers it.** Cancelling or a timeout ends only the caller's wait.
- **Restart on connect:** kept from the original, but only if no greeting arrives by itself. See *Connecting*.

## Files, in `src/Protocol/`

| File | Contents |
|---|---|
| `GrblResponse.cs` | The answer types |
| `GrblResponseParser.cs` | `static GrblResponse Parse(string line)`. Never throws. |
| `ControllerState.cs` | Immutable `record`, and `Apply(GrblResponse)` that returns a new one |
| `GrblSettings.cs` | The `$n=value` values and typed access |
| `GrblTexts.cs` | Descriptions of errors, alarms and settings. `Error` and its table exist since Phase 03. |
| `GrblCompatibility.cs` | `static (ControllerCompatibility, string Reason) Judge(greeting, version)` |
| `GrblLine.cs` | `static string? Problem(string line, int receiveBuffer)`: the line rules below, `null` if the line can be sent |
| `GrblConnection.cs` | Reading, status queries, sending |
| `CSV/` | Unchanged copies of `alarm_codes.csv`, `error_codes.csv` and `setting_codes.v1.1.csv` from `LaserGRBL/CSV/`, embedded |

`Protocol` references `Core`. Tests go in `tests/Protocol.Tests/`.

## Answers

| Line | Type | Notes |
|---|---|---|
| `ok` | `Ok` | |
| `error:22` | `Error(22)` | Also `error: text` of old versions: number 0 and the text |
| `ALARM:3` | `Alarm(3)` | |
| `<Idle\|MPos:0.000,0.000,0.000\|FS:0,0\|WCO:1.000,2.000,0.000>` | `Status` | See below |
| `Grbl 1.1h ['$' for help]` | `Greeting(text, family, major, minor, letter)` | Pattern `^Grbl (\d+)\.(\d+)(\w)?`, family `Grbl` |
| `GrblHAL 1.1f …`, `Grbl-Vigo:1.1f\|Build…` | `Greeting`, with family `GrblHAL` or `Grbl-Vigo` | The original recognizes them too (`Core/GrblCore.cs:2311`) |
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
    ControllerCompatibility Compatibility, string? Greeting,
    bool CommandOverdue,            // see Command lifecycle
    MachineState Machine, int? SubState,
    Vector3m? MachinePosition, Vector3m? WorkOffset, Vector3m? WorkPosition,      // null: not known yet; always in mm
    decimal? Feed, decimal? Power, int FeedOverride, int RapidOverride, int PowerOverride,
    string Pins, int? AlarmCode, string? Version, int ReceiveBuffer, GrblSettings Settings, DateTimeOffset? LastStatus);
```

- GRBL sends `WCO` and `Ov` only now and then. Keep the last value.
- `WorkPosition = MachinePosition - WorkOffset`. If the status has `WPos`, calculate the machine position instead.
- **`$13=1` makes GRBL report in inches.** The original ignores this. See *Inches* below.
- A greeting resets machine state, alarm, overrides, positions and offset. Settings stay until they are read again.
- `ReceiveBuffer` is 128 until `[OPT:…]` says otherwise. Ignore values below 64 and above 1,024.
- `GrblSettings`: `LaserMode` (`$32`), `MaxPower` (`$30`), `MinPower` (`$31`), `HomingEnabled` (`$22`), `SoftLimits` (`$20`), `MaxRateX/Y`
  (`$110/$111`), `TravelX/Y` (`$130/$131`), `AccelerationX/Y` (`$120/$121`), `ReportsInches` (`$13`). Each is nullable:
  **unknown is not the same as a default value.** A `Setting` line changes a value, and so does the `ok` to our own `$n=value`.

### Inches (`$13=1`)

Seen in the simulated GRBL on 2027-01-01, with the machine at X 76.2 mm and Y 25.4 mm:
`<Idle|MPos:3.0000,1.0000,0.0000|FS:0.0,0|WCO:3.0000,0.0000,0.0000>`.

| In inches: multiply by 25.4 | Never converted |
|---|---|
| `MPos`, `WPos`, `WCO` | `S` in `FS` and `[GC:…]`, `Ov`, `Bf`, `Ln`, `Pn`, `A` |
| The feed in `FS` and `F` (inches per minute) | All `$n` settings: `$110` and `$130` stay in mm |
| `[G54:…]` to `[G59:…]`, `G28`, `G30`, `G92`, `TLO`, `PRB`, and `F` in `[GC:…]` | Lines that we send: `G20` and `G21` decide there, not `$13` |

- **Convert once,** in `Apply`. The parser returns the numbers as they were printed. Everything outside `ControllerState` is in mm.
- **`$13` unknown: positions, offsets and feed are `null`,** and movement and jobs are refused. Do not guess from the number of
  decimals.
- **The unit changes with the `ok` to `$13=n`.** A `?` sent together with `$13=0` was still answered in inches, before the `ok` (run).
  Then clear position, offset and feed, because the next status may contain only some of them.
- **Each field is converted by itself.** A status without `WCO` or `FS` keeps the last converted value, and it must not be converted
  a second time.
- **Resolution:** 4 decimals of an inch are 0.00254 mm. Comparing two reported values needs a tolerance of 0.005 mm in inches and
  0.001 mm otherwise. Put this in one property, `PositionTolerance`.

## Compatibility

`public enum ControllerCompatibility { Unknown, Supported, Unsupported }`. It is judged from the greeting, and again after `$I` and
after every new greeting.

| State | When |
|---|---|
| `Supported` | Family `Grbl`, version 1.1 with any letter, and `[VER:…]` does not contradict it |
| `Unsupported` | A recognized greeting of something else: `Grbl 0.9`, `Grbl 1.0`, **any version above 1.1** (`Grbl 1.3a`, `Grbl 3.7`), `GrblHAL`, `Grbl-Vigo` |
| `Unknown` | Before the greeting; text arrived but no known greeting; or `[VER:x.y…]` names a version other than 1.1 |

- `[VER:…]` contradicts only if it starts with a number of the form `x.y` that is not `1.1`. A text such as `V45.2` does not: makers write
  their own versions there. It is shown to the user. `$I` without an answer changes nothing.
- **`Supported` means that the rules of GRBL 1.1 are applied. It does not mean that this firmware was tested.** The window says
  "GRBL 1.1h", never "tested".
- There is no "continue anyway". A controller that should be supported gets a recording in the tests and a change in `Judge`.

| | `Supported` | `Unknown` and `Unsupported` |
|---|---|---|
| Real-time: reset, pause, cancel jog | Yes | **Yes, always** |
| Real-time: resume `~` | Yes | No, it starts movement |
| Status query every 200 ms | Yes | No. So positions stay `null`, and `NotResponding` is not judged. |
| `$I` while connecting | Yes | Yes, once |
| `$$`, `$G`, `$#` while connecting | Yes | No |
| Single commands by the user | All, within the rules of 06 | Only `$`, `$$`, `$I`, `$G`, `$#`, `$N` |
| `$n=value`, `$X`, `$H`, `$J=`, G-code | Yes | No |
| Job | After the start checks of 05 | No |

`GrblConnection` enforces this table itself, so that no caller can forget it. A refused command ends with `NotSent` and
`NotAllowed`. If the state changes during a job, a new greeting has arrived, and the job has failed anyway.

Messages: `Unsupported`: "This controller is not GRBL 1.1. It says: …. You can look at it, but not move it." `Unknown`: "This controller was
not recognized. It says: …. You can look at it, but not move it."

## Connection

```csharp
public sealed class GrblConnection : IDisposable
{
    public GrblConnection(Stream stream, TimeProvider time);
    public ControllerState State { get; }
    public event Action<ControllerState>? StateChanged;
    public event Action<TrafficLine>? Traffic;                 // everything sent and received, for the log
    public Task ConnectAsync(CancellationToken cancel);
    public Task<CommandResult> SendAsync(string line, TimeSpan timeout, CancellationToken cancel = default);
    public bool SendRealtime(RealtimeCommand command);         // false: not written
    public JobLease? TryBeginJob();                            // null: something is waiting or not allowed. Used in 05.
}

public enum CommandOutcome { Answered, NotSent, NoAnswer }      // NoAnswer: it was sent, and GRBL may carry it out
public enum CommandFailure { Cancelled, TimedOut, CommandOverdue, JobActive, NotAllowed, Alarm, ControllerRestarted, Disconnected }
public sealed record CommandResult(CommandOutcome Outcome, GrblResponse? Response, CommandFailure? Failure);
public enum RealtimeCommand : byte { Reset = 0x18, StatusQuery = (byte)'?', Resume = (byte)'~', Hold = (byte)'!', CancelJog = 0x85 }
```

**Threads.** One background thread reads with blocking `Stream.Read`. One timer sends `?`. One lock protects the two
lists of commands and the state. Events are raised **after** leaving the lock, on the thread that caused them; the user
interface moves them to its own thread.

**Writing** happens directly, under a second lock used only for writing. This cannot block for long, because never more than
127 bytes are unanswered. Real-time bytes are one byte, not followed by a newline, not counted and not answered.
Whoever sends a line takes the write lock first, then the state lock to move the command to the sent list, leaves the state lock, and
writes. So the order of the list is the order on the wire.

**Counting:** a command is sent only if the unanswered bytes, including its newline, stay at or below `ReceiveBuffer - 1`.
Each `ok` or `error` belongs to the oldest sent command. An answer without a sent command is logged as an anomaly.
**After a command that writes to GRBL's memory, nothing else is sent until its answer,** because GRBL stops listening while it writes.
These are `$n=`, `$Nn=`, `$I=`, `$RST=`, `G10 L2`, `G10 L20`, `G28.1` and `G30.1` (GRBL's `interface.md`). The G-code ones can occur in a
file, so the rule also holds in a job.

**Status query:** `?` every 200 ms. Never wait for the answer to a particular `?`: in a test, 1 of 100 was not answered. After
5 s without any status while connected: `NotResponding`. The next status ends it. Do not raise it while `$H` or a command that writes to memory is
unanswered: GRBL sends no status then (source).

**Connecting:**

1. Wait up to 2 s for a greeting. Many boards restart when the port is opened, and ignore everything until they have started.
2. None: send reset (`0x18`) and wait up to 2 s. Repeat up to 4 times. Then: if nothing at all was received, fail with a clear message.
   If text came but no known greeting, go on as `Unknown`, with the first 200 characters as the greeting.
3. Wait 500 ms, and until 100 ms pass without a new line. Judge the compatibility. Then send `$I`, and only if `Supported` `$$`, `$G`,
   `$#`, one after another, 10 s each.
4. `error:8` on any of them means that the machine is moving: go on without that information. Ask again, once, at the next `Idle`. Until
   `$$` is answered, `$13` is unknown, and movement and jobs are refused.
5. `Ready`. If GRBL is in Alarm, it stays there. The port never sends `$X` or `$H` by itself.

**Greeting while Ready:** all commands end with `ControllerRestarted`. It was expected after our own `0x18`, and after `$RST=…` and the
`$C` that ends check mode: both restart GRBL after their `ok` (run). Any other greeting is reported as an unexpected restart. In every case
judge the compatibility again. After an expected reset with the same greeting the settings stay valid; otherwise, and always after
`$RST=`, repeat steps 3 to 5.

## Command lifecycle

A command is **waiting** (not sent, no byte written), then **sent** (in the sent list, from just before its first byte is written), then
**answered**. Two lists, both first in, first out. The caller's wait is separate from the command: it can end earlier, and the command
then stays where it is.

| Event | Command is waiting | Command is sent |
|---|---|---|
| `ok` or `error` | | The oldest leaves the list. Its caller gets `Answered`. |
| Caller cancels | Removed, never sent: `NotSent`, `Cancelled` | `NoAnswer`, `Cancelled`. **It stays in the list,** its bytes still count, and its answer is still expected. |
| Timeout | Does not run yet: it starts when the command is sent | `NoAnswer`, `TimedOut`. It stays in the list, and `CommandOverdue` becomes true. |
| Late answer | | Removes the command as usual. No caller is told. The log marks it "late". Its effect still counts: a late `ok` to `$13=1` changes the unit. |
| Our own reset | `NotSent`, `ControllerRestarted`, at once | Answers before the greeting still count. At the greeting, the rest: `NoAnswer`, `ControllerRestarted` |
| Greeting | `NotSent`, `ControllerRestarted` | `NoAnswer`, `ControllerRestarted` |
| `ALARM:n` | `NotSent`, `Alarm` | Stays: GRBL may still answer, for example with `error:9`. After `ALARM:1` or `ALARM:2` GRBL waits for a reset, so the answers may never come. |
| Stream ends, throws, or a write fails | `NotSent`, `Disconnected` | `NoAnswer`, `Disconnected` |
| `Dispose` | `NotSent`, `Disconnected` | `NoAnswer`, `Disconnected` |

- **Why a sent command keeps its place:** GRBL's answers have no number. If the cancelled command left the list, its `ok` would be taken
  for the answer to the next one, and every later answer would be shifted by one.
- **While a command is overdue, no new line is sent.** Waiting commands end with `NotSent`, `CommandOverdue`, and new ones are refused
  the same way, because a jog that starts minutes later is dangerous. The late answer ends this. If it never comes, only a reset by the
  user or a new connection does: the answer may have been lost, and then nobody knows which answer belongs to which line. The port never
  resets by itself here. Real-time commands and the status query go on.
- **The timeout belongs to the command, not to the caller:** it also runs after the caller has cancelled.
- **Cancelling does not undo anything.** The machine may still carry out the line. The user interface says "sent, not confirmed", not
  "cancelled". To stop a movement, use `CancelJog`, or `Hold` and `Reset`.
- **Timeouts:** 10 s for queries, settings, `$X`, `G92` and `$J=`; 120 s for `$H`; none (`Timeout.InfiniteTimeSpan`) for lines typed
  by the user, because `G4 P60` or a full buffer is normal.
- **No exceptions for these outcomes.** `SendAsync` throws only `ArgumentException`, for a line that breaks the rules below.

**Concurrent callers.** Every member can be called from any thread. Lines are sent in the order in which the calls took the lock; no
line overtakes another, not even a short one that would still fit. One line is never mixed with another. Cancellation, timeout, answer
and disposal are decided under the same lock: the first one wins, and each task is completed exactly once, outside the lock, with
`RunContinuationsAsynchronously`. A token that is already cancelled sends nothing.

**Jobs and single commands exclude each other.** `TryBeginJob` succeeds only if both lists are empty, nothing is overdue and the
controller is `Ready` and `Supported`. Until the `JobLease` is disposed, `SendAsync` answers `NotSent`, `JobActive`. Real-time commands are
always possible. This replaces `TrySend` on the connection in the earlier plan of 05: it is now a member of `JobLease`, so nobody
else can use it.

**Cancelling `ConnectAsync`** closes the connection, as `Dispose` does.

**Dispose** can be called from any thread, also from an event handler, and more than once. It ends all commands as above, closes the stream,
and raises one last state, `Disconnected`. It does not wait for the reader thread. The reader's exception is expected then and is not
reported (run: closing a serial port with a waiting read took 2 ms). Afterwards `SendAsync` gives `NotSent`, `Disconnected`, and
`SendRealtime` returns `false`. **Dispose sends nothing and does not stop the machine:** GRBL finishes what it has received. Stopping
first is the task of 05 and 06.

## What may be sent

`GrblLine.Problem` is the only place with these rules. `SendAsync` and the job use it. The connection never changes a line; it only adds
the end.

| Subject | Rule | Reason |
|---|---|---|
| End of line | The connection adds exactly one `\n` | `G21\r\n` gave two `ok` (run), which would shift all later answers |
| `\n` or `\r` in the text, also at the end | Refused, never cut off or split | One text would become several commands with several answers |
| Empty, or only spaces | Refused | GRBL answers `ok` (run), but there is nothing to do. 05 skips such lines, and the console ignores them. |
| Only a comment, such as `(note)` | Allowed in `SendAsync` | GRBL answers `ok` (run). 05 skips them. |
| Spaces | Sent as they are, and counted | GRBL removes them. They use its receive buffer all the same. |
| Characters | Only from space (`0x20`) to `z` (`0x7A`), without `?` and `!` | `?`, `!`, `~` and bytes from `0x80` act at once, **also in the middle of a line** (run: `G2?1` gave a status and then `ok`) **and inside a comment** (source: `serial.c` takes them out before the line is read). GRBL silently drops unknown bytes from `0x80`. |
| Tab and other control characters | Refused | GRBL ignores a tab, but `0x18` is a reset. One simple rule for all. The console turns a tab into a space. |
| Length as GRBL stores it, without spaces and comments | At most 79 | 79 were read, 80 gave `error:11` (run) |
| Length as sent, with `\n` | At most `ReceiveBuffer - 1` | A longer line could never be sent |

`GrblCheck.MaxLineLength` in `Core` already holds the 79. Use it, do not repeat the number. Encode with ASCII.

**Real-time commands** have their own method and their own type, so a text can never contain one and a number can never be passed by
mistake. `SendRealtime` throws `ArgumentOutOfRangeException` for a value that is not in `RealtimeCommand`. Write the byte itself: `0x85` sent
through a text encoding would become two bytes. Left out on purpose: `0x84` (safety door), `0x9E` (laser on or off during a pause), `0xA0` and
`0xA1` (coolant). Phase 09 adds the overrides `0x90`–`0x97` and `0x99`–`0x9D`.

## Simulated GRBL

Source, commits, license and build are in `docs/development/building.md`, section *Simulated GRBL*.

| Platform | Build | Runs |
|---|---|---|
| macOS 27.2, Apple Silicon | Yes, last on 2027-01-01 | Yes: version, pause, stop, reset and the checks in this plan |
| Linux | **Not tried** | **Not tried** |
| macOS on GitHub, Windows | Not tried | Not tried |

**Blocker for Linux.** The simulator's README names Linux as supported, and the macOS build uses its Linux source file. This is a good
sign, not a proof. Neither this Mac nor the current workflow can show it. Step 1 settles it. If it fails on Linux, the tests
against the simulator are reported as skipped there, the blocker stays in `RISKS.md`, and Linux protocol support is not called
verified. The work on macOS does not depend on it.

## Steps

1. **Simulator in the workflow:** run `build.sh` on `ubuntu-latest` and `macos-latest`. It builds the simulator and checks its version. Record
   the result in `docs/testing/strategy.md` before relying on it. The project owner approved building it there on
   2027-01-01. The push itself still needs their approval.
   Then copy the CSV files; `GrblTexts` with tests. An unknown number gives "Error 99", not an exception.
2. Line rules, answer types and parser with a theory test per row above.
3. State, settings, inches and compatibility.
4. `ScriptedController` in the tests: a `Stream` that answers from a table and records what it receives, with a
   `FakeTimeProvider` written by hand (about 30 lines). No real waiting in these tests.
5. `GrblConnection` with the command lifecycle, first against `ScriptedController`.
6. `SimulatedGrblProcess` in the tests: starts `grbl_sim.exe -n -t 20 -s step.out -b block.out` in a new empty folder and
   presents its input and output as one `Stream`. Only this process may be the "controller" in tests.
7. Tests against the simulated GRBL. Skip them with a clear message if it was not built, and **report them as skipped.**
   In the workflow they run where step 1 succeeded.
8. Documents. Mark the original's emulator as replaced.

## Tests

- Every row of the answer table, plus: truncated lines, `<>`, `<Idle`, `error:`, `ALARM:`, 10,000 random strings. None may
  throw. All pass with the language set to `it-IT` and `tr-TR`.
- Bytes split at every possible place, and lines ending in `\r\n` or `\n`.
- `WCO` in one status and missing in the next: the work position stays right.
- Startup line `>G0X0:ok` does not answer a pending command.
- No greeting, then one after the second reset: connected. Never one: fails after 10 s of simulated time.
- Text but no known greeting: `Ready` and `Unknown`, and only `$I` was sent.
- 200 commands queued at once: unanswered bytes never exceed 127. **The simulated GRBL never loses bytes when its buffer
  overflows, so `ScriptedController` must check this limit itself.**
- Restart, end of stream and an exception while commands wait: every waiting `SendAsync` finishes, with the outcome of the table.
- Simulated GRBL: connect and read all settings; `G0 X10` ends at X10; `G1 X10` without feed gives `Error(22)`; after
  `G92 X5` the work position is 5; `$X` after an alarm works.

**Inches.** Use these lines; the first four are recordings, without `Pn`, with the machine at 76.2, 25.4, 0 mm and the offset 76.2, 0, 0 mm.

| `$13` | Status | Expected, in mm |
|---|---|---|
| 1 | `<Idle\|MPos:3.0000,1.0000,0.0000\|FS:0.0,0\|WCO:3.0000,0.0000,0.0000>` | Machine 76.2, 25.4, 0; offset 76.2, 0, 0; work 0, 25.4, 0 |
| 1 | `<Idle\|WPos:0.0000,1.0000,0.0000\|FS:0.0,0\|WCO:3.0000,0.0000,0.0000>` | The same |
| 0 | `<Idle\|MPos:76.200,25.400,0.000\|FS:0,0\|WCO:76.200,0.000,0.000>` | The same |
| 0 | `<Idle\|WPos:0.000,25.400,0.000\|FS:0,0\|WCO:76.200,0.000,0.000>` | The same |
| 1 | then `<Run\|MPos:3.0712,1.0000,0.0000\|FS:15.4,0>` | Machine X 78.00848; offset still 76.2; feed 391.16 |
| 1 | then `<Run\|WPos:0.5000,1.0000,0.0000>` | Machine X 88.9; offset 76.2, feed 391.16 unchanged |
| 1 | then `<Hold:0\|MPos:3.5000,1.0000,0.0000\|F:10.0>` | Machine X 88.9; feed 254; power unchanged |
| 1 | then `<Idle\|WCO:1.0000,0.0000,0.0000>` | Machine X unchanged 88.9; offset 25.4; work X 63.5 |
| 1 | `<Idle\|WPos:1.0000,0.0000,0.0000>` as the very first status | Work X 25.4; machine and offset `null` until a `WCO` arrives |
| 1 | `<Idle\|MPos:1.0000,0.0000,0.0000>` as the very first status | Machine X 25.4; offset and work `null` |
| 1 | `<Idle>`, and `FS:0.0,500` | Nothing changes; power 500, not 12,700 |
| unknown | Any of them | State and power are set; positions, offset and feed `null` |

Also: 50 statuses without `WCO` in a row do not change the offset; changing `$13` from 0 to 1 and back, with a status between command and
`ok`; `$110=500.000` stays 500 with `$13=1`; `[G92:2.0000,…]` is 50.8 mm. Against the simulated GRBL: the same position with all four
combinations of `$13` and `$10`, at rest and during a movement.

**Compatibility.** `Judge` with `Grbl 1.1h`, `Grbl 1.1f`, `Grbl 1.1`, `Grbl 0.9j`, `Grbl 1.0c`, `Grbl 1.3a`, `Grbl 3.7 [FluidNC …`, `GrblHAL 1.1f`,
`Grbl-Vigo:1.1f|…`, `start`, `Smoothie`, nothing, and with `[VER:1.1h.20190830:]`, `[VER:V45.2:]`, `[VER:0.9j.…]`. Every cell of the permission table,
with the exact bytes that were sent. Supported, then a restart with another greeting: movement is refused.

**Line rules.** Every row of the table, and each refused line sends **no byte**. `G21\n`, `\nG21`, `G21\r`, `G21\nM3 S1000`. Lengths 79 and 80, with and
without spaces and a comment; a line of exactly `ReceiveBuffer` bytes with its end. All 256 byte values for `SendRealtime`: only five are accepted.
Each writes exactly that one byte.

**Lifecycle,** with the scripted controller. In every test, a second command after the affected one must get **its own** answer, so let the
first be answered `ok` and the second `error:20`.

- Cancel while waiting: never sent. Cancel after sending: the caller returns at once, the late `ok` is not given to the next command, and the
  counted bytes fall only then. Cancel all of five sent commands.
- Timeout: `CommandOverdue`; waiting commands end unsent; new ones are refused; `Hold` and `Reset` are written; a late answer clears it; a
  greeting clears it. Cancelled first, then overdue.
- Late `ok` to a cancelled `$13=1`: the next status is read in inches.
- Cancel, answer, timeout and `Dispose` at the same moment, 10,000 times with a fixed seed: each task finishes once, and no answer goes to
  the wrong command.
- 8 threads with 200 commands each, while another sends real-time commands: the bytes on the wire are whole lines, each thread's own
  lines are in order, and every answer matches.
- `Dispose` while connecting, waiting and sent, twice, from an event handler, and while a write is blocked. Nothing is sent by it.
- Reset with three sent commands, one `ok` before the greeting: one `Answered`, two `NoAnswer`.
- `G10 L2 P1 X0` and `$30=1000`: nothing follows before the answer.
- `TryBeginJob` with a cancelled but unanswered command: `null`.

## Result

Steps 1 to 8 are done, except that the workflow with the simulator has not run yet: that needs a push.

**Tests on macOS, 2027-01-01:** 182 in `Protocol.Tests` passed, 8 of them against the simulated GRBL. Those 8 passed 3 times. Ten deliberate
mistakes in scratch copies of the code, such as a cancelled command that leaves the list, were each found by at least one test.

What the plan left open or that was done differently:

| Subject | Now |
|---|---|
| `ControllerState` | Also has `Failure`, `CompatibilityReason`, `Offsets` (the answer to `$#`) and `ParserWords` (the answer to `$G`) |
| Events | One after another, in the order in which things happened. So an event can be raised by another thread than the one that caused it. |
| A line between our own reset and the greeting | Refused with `NotSent`, `ControllerRestarted`: GRBL would lose it |
| `NotResponding` | New and waiting lines end with `NotSent`, `NotAllowed`, so that nothing starts by surprise later. It is not judged after `ALARM:1` and `ALARM:2`, because GRBL then answers nothing until a reset (source). |
| `$C` | Nothing follows before its answer, because it can restart GRBL |
| A restart that we did not cause | The settings count as unknown until they are read again |
| Waiting for silence while connecting | At most 5 s, so that a controller that never stops talking can still be shown |
| `JobLease` | Only reserves the connection. `TrySend` comes with 05, as planned there. |

**Not known without the real controller:** its greeting, whether its `[VER:…]` is a plain number, and whether it adds lines or fields. `[VER:45.2…]` without
the `V` would be judged as `Unknown`, and movement would be refused. This errs on the safe side and is corrected with a recording.

## Acceptance criteria

- [x] All tests pass; the ones against the simulated GRBL were really run on macOS.
- [x] Linux: the simulator was built and its tests were run there, **or** the blocker is still listed and the tests are reported as skipped. **The blocker is still listed.**
- [x] `Protocol` refers to no UI, no serial library and no `Console`.
- [ ] If the project owner supplied the output of their controller, it is a test fixture. **Not supplied yet.**

## Traps

- **A caller that stopped waiting is not a command that was stopped.**
- A reset during a movement gives `ALARM:3` first, and the greeting 0.7 s later (run).
- `ALARM` state survives a reset. `$X` or homing ends it.
- `$$`, `$I`, `$G` and `$#` give `error:8` while moving.
- GRBL reports `Idle` during a pause made with `G4`.
- The simulator takes its time: with `-t 20`, 30 mm at 500 mm/min took more than 1 s, and 500 moves of a few mm took minutes. Keep movements
  in tests short.
- The simulator needs its folder to be writable and leaves files there. Delete the folder afterwards, and stop the process
  by its own handle.
