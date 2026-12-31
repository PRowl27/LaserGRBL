# Phase 05 — Job control

**Status:** pending. **Needs:** 04.

## Objective

Send a whole file, pause it, resume it, stop it, and handle every failure correctly. Everything is proved with the scripted
controller and the simulated GRBL.

**Out of scope:** user interface (06), real ports, live overrides, resume from a line, several passes, check mode.

**Safety:** this is the code that switches a laser on. Do not shorten the failure tests, and do not add a way to skip a
start check.

## Decisions

R5 to R9 of the [roadmap](../ROADMAP.md#decisions), with the evidence there. In addition:

- **One class owns the job.** The user interface can only ask it to start, pause, resume, stop or reset.
- **Every failure ends in the same way:** nothing more is sent, the laser is off, and the message says which line failed and
  what may already have been done.
- **Nothing resumes, unlocks, homes or reconnects by itself.**
- **Buffered lines cannot be recalled.** GRBL has already accepted up to 127 bytes and 15 moves. So a stop uses a real-time
  pause and a reset, never a queued `M5`.

## Files, in `src/Protocol/`

| File | Contents |
|---|---|
| `JobCheck.cs` | `static IReadOnlyList<JobIssue> Check(GrblFile file, ControllerState state)` |
| `JobRunner.cs` | The state machine below |
| `JobProgress.cs` | Immutable progress for the user interface |

```csharp
public enum JobPhase { Idle, Running, Pausing, Paused, Resuming, Stopping, Finishing, Completed, Stopped, Failed }
public sealed record JobIssue(bool Blocks, string Message, int? LineNumber);
public sealed record JobProgress(JobPhase Phase, int Sent, int Answered, int Total, TimeSpan Elapsed, TimeSpan? Remaining,
                                 string? Message, int? FailedLine);
```

`GrblConnection` gets one more member for this: `bool TrySend(string line, Action<GrblResponse> answered)`. It sends at once
if the line fits in the buffer, and otherwise returns `false`. Tests use the same method.

## Checks before a job

**Blocks the job:**

| Condition | Message to the user |
|---|---|
| Not `Ready`, or the machine is not `Idle` | State what it is instead |
| Not GRBL 1.1 | "Only GRBL 1.1 is supported. This controller says: …" |
| `$32` is not 1, or unknown | "Laser mode is off. Without it, the laser stays on when a job is paused. Set $32=1 in the controller." |
| No program, or nothing to send | |
| `file.Problems` not empty | List the first 20 with line numbers |
| The file has a `$` line | "Controller commands in a file are not sent: line …" |
| A job or a single command is still active | |

**Warns, and the user may continue:**

| Condition | |
|---|---|
| Width or height of the moving range is greater than `$130` or `$131` | Only the size can be compared. Where the origin lies on the table is not known. |
| `PositionIsUncertain` | The preview may be wrong |
| Highest `S` is greater than `$30` | GRBL limits it to 100% |
| Highest `S` is less than 10% of `$30` | The file was probably made for another `$30`. Always show the highest power in percent of `$30`. |
| A feed rate is greater than `$110` or `$111` | GRBL limits it |
| No line switches the laser on | |
| An override is not 100% | |

## What is sent

1. **Header:** `G90 G21 G94 G17`, then `M5 S0`, then `G0`. The controller then has the same state as the parser at the start. The
   coordinate system is **not** changed, because the origin belongs to it.
2. **File:** `SerialData` of every command. Skip empty lines, comment-only lines and `%`. They count as done.
3. **Footer:** `M5`, `G90 G21`, `G0 X0 Y0`, `G4 P0.01`. GRBL answers `G4` only when all moves are done.
4. `Finishing` lasts until `G4` is answered **and** a later status says `Idle`. Then `Completed`.

Before writing any line, check that it consists of characters from space to `z` and has no `!`, `?` or `~`. GRBL would take these
as real-time commands. `GrblCheck` already refuses them, so finding one is an internal error: `Failed`.

## State machine

| Phase | Event | Action | Next |
|---|---|---|---|
| Idle, Completed, Stopped, Failed | Start, no blocking issue | Remember the work offset; send while there is room | Running |
| Running | `ok` | Count; send while there is room | Running |
| Running | All sent and only the footer left | | Finishing |
| Running, Finishing | Pause | Send `!`; stop sending lines | Pausing |
| Pausing | Status `Hold:0` | | Paused |
| Pausing | 10 s without `Hold:0` | Stop sequence | Stopping |
| Running, Finishing | Status `Hold` or `Door`, not requested by us | `M0` in the file, a button on the machine, or its door. Stop sending. | Paused, with the cause |
| Paused | Resume | Refuse while the state is `Door:1`, `Door:2` or `Hold:1`. Otherwise send `~`. | Resuming |
| Resuming | Status `Run` or `Idle` | Continue sending | Running |
| any active | Stop | Stop sequence | Stopping |
| any active | `error:n` | Stop sequence; remember line and reason | Stopping → Failed |
| any active | `ALARM:n` | Send nothing. GRBL has already stopped and switched the laser off. | Failed |
| any active | Unexpected greeting | Send nothing. The controller restarted. | Failed |
| any active | `NotResponding` | Send `!` and then `0x18`, in case they arrive | Failed |
| any active | Connection ends | | Failed |
| Stopping | Sequence finished | | Stopped or Failed |

`Pausing` also stays correct if `ok` answers still arrive: count them. An answer without a line, or more answers than lines, is
an internal error: stop sequence, `Failed`.

**While status reports keep coming, there is no time limit for an `ok`.** One slow move can take minutes.

## Stop sequence

Measured in simulation: no alarm and no lost position in 9 of 9 runs, laser off in 6 of 6.

1. Send `!` **immediately**, before anything else and without asking.
2. Wait for `Hold:0`, asking for the status every 50 ms. Continue at once if the state is already `Alarm`. After 2 s, or if no
   status arrives for 500 ms, go on anyway. The position may then be lost.
3. Remember the machine position from the last status, and send `0x18`. The reset switches the laser off and empties the
   buffers.
4. Wait up to 5 s for the greeting. Without it: `Failed`, "The controller did not confirm the stop. Switch off the laser at the
   machine."
5. Every reset clears the `G92` offset. If the machine is `Idle`, no `ALARM:3` came, and the work offset now differs from the
   one at the start of the job by more than 0.001 mm: send `G21`, then `G92 X… Y… Z…` with *machine position − offset at the
   start*, 3 decimals. Check the next `WCO`.
6. If the machine is in `Alarm`, or step 5 failed: "The position may be wrong. Set the origin again."

A second Stop during steps 1 and 2 goes to step 3 at once. **Reset** is a separate request: step 3 immediately, from every
phase, also without a job.

## Messages after a failure

Always say: the line number and text, GRBL's reason, and "Up to n lines after it may have been carried out", with n the number
of unanswered lines. After a lost connection add: "The machine may still finish moves that it has already received. Use the
switch on the machine if the laser is on."

## Time remaining

`remaining estimate of the file × elapsed / estimate of the lines answered`, starting after 10 s and 1% of the estimate, whichever
is later. Paused time does not count. Calculate cumulative estimates once per file.

## Steps

1. `JobCheck` with tests. 2. `TrySend`, and the runner for a job without incidents. 3. Pause and resume. 4. Stop sequence.
5. Each failure row. 6. Simulated GRBL tests. 7. A random test. 8. Documents, including the list of intended differences from
the original in `MIGRATION.md`.

## Tests with the scripted controller

- Every row of both tables. For every failure row, afterwards assert: phase `Failed`, line number, and **no byte sent after the
  failure except those in the table.**
- Bytes for the file `G1 X1 F600` / `(note)` / `%` / `G1 X2`, exactly:
  `G90G21G94G17`, `M5S0`, `G0`, `G1X1F600`, `G1X2`, `M5`, `G90G21`, `G0X0Y0`, `G4P0.01`, each with `\n`. `GrblCommand` removes the spaces.
- `error:20` for the third of five waiting lines: the message names the third.
- Stop during Running, Pausing, Paused, Resuming and Finishing. Stop twice. Stop when the controller never answers.
- Origin: machine at X30, offset 10 at the start, reset clears it → `G92X20.000Y…Z…` is sent.
- Random test: 10,000 sequences of answers, delays, requests and failures with a fixed seed. Always: at most 127 unanswered
  bytes; no line after `Stopping`; it always reaches a final phase; at most one `~` per Resume.

## Tests with the simulated GRBL

`step.out` with `-r 0.01` records position and laser output over time. Run cases in parallel, each in its own folder.

| Case | Expected |
|---|---|
| `sailfish_point.nc` complete | `Completed`; machine at X0 Y0; no error; laser output 0 at the end |
| Pause at 5 places, wait 1 s, resume | Laser output 0 during the pause; same end; the path has no gap |
| Stop at 10 places | `Stopped`; `Idle`; laser 0; work position the same as before the reset, within 0.01 mm |
| `G92` origin at X10 Y10, then stop | Offset restored |
| `G1 X10 F600` / `G41` / `G1 X20`, sent past the start check | `Failed`, line 2, error 20 |
| `M0` in the file | Paused with its cause; continues after Resume |
| Simulator process ended in the middle | `Failed` within 1 s |
| `$32=0` | Start is refused |

## Acceptance criteria

- [ ] All tests pass; the ones with the simulator were really run on macOS, 3 times in a row.
- [ ] No code path sends a line without the start checks, except single commands that the user gives.
- [ ] The project owner has confirmed R5 to R9.
- [ ] The report says that nothing was tested on hardware.

## Traps

- Several `!` in a row are harmless. `~` in `Hold:1` can be lost, so wait for `Hold:0`.
- After `ALARM:1` or `ALARM:2`, GRBL accepts nothing but a reset, and after that `$X` or `$H`.
- The simulator runs up to 20 times faster than reality. Use its speed factor 1 for tests that measure what happens **during**
  a pause or a stop.
