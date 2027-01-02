# Phase 05 — Job control

**Status:** works in simulation on macOS. Not run on Linux yet. **Needs:** 04. **Revised 2027-01-01:** power limits, and position and origin after pause, reset and stop. New
choices: R16 and R17 in the [roadmap](../ROADMAP.md#decisions).

## Objective

Send a whole file, pause it, resume it, stop it, and handle every failure correctly. Everything is proved with the scripted
controller and the simulated GRBL.

**Out of scope:** user interface (06), real ports, live overrides, resume from a line, several passes, check mode.

**Safety:** this is the code that switches a laser on. Do not shorten the failure tests, and do not add a way to skip a
start check.

## Decisions

R5 to R9, R16 and R17 (accepted on 2027-01-01; R17 provisionally, in a changed form) of the [roadmap](../ROADMAP.md#decisions), with the evidence there. In addition:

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

The runner gets a `JobLease` from `GrblConnection.TryBeginJob()` (04) and keeps it until a final phase. While it exists, nobody else can
send lines. Its member `bool TrySend(string line, Action<CommandResult> answered)` sends at once if the line fits in the buffer, and
otherwise returns `false`. Tests use the same method. Lines of a job have no timeout and cannot be cancelled one by one: a job ends only
through the state machine below.

## Checks before a job

**Blocks the job:**

| Condition | Message to the user |
|---|---|
| Not `Ready`, or the machine is not `Idle` | State what it is instead |
| `Compatibility` is not `Supported` (04) | The message of 04, with the greeting |
| `$32` is not 1, or unknown | "Laser mode is off. Without it, the laser stays on when a job is paused. Set $32=1 in the controller." |
| `$30` or `$31` unknown | "The power range of the controller is not known. Connect again." |
| `$30` is not greater than `$31` | "The power limits are wrong: $30=… must be greater than $31=…. The laser would be at full power all the time." |
| `$13` unknown | "The unit of the position is not known. Connect again." |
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
| The highest `S` is less than 10% power | The file was probably made for another `$30` |
| A line has an `S` above 0 but below `$31` | GRBL raises it to `$31`. Show how many lines. |
| A feed rate is greater than `$110` or `$111` | GRBL limits it |
| No line switches the laser on | |
| An override is not 100% | |
| `PositionDoubtful` (see *Stop sequence*) | "The position may be wrong since the last stop. Check the origin." |

The start dialog always shows the lowest (above 0) and highest power of the file as `S` and in percent, with `$30` and `$31`.

### Power in percent

`PowerScale` in `src/Protocol/` is the only place that calculates this. The formula is from GRBL's `spindle_control.c`.
The limits were also seen in the simulated GRBL: `FS` showed the limited `S` as in this table, for `S` 0 to 2000 with four pairs of `$30` and
`$31`. `FS` shows an `S` value, not the step, so the steps themselves are from the source only.

| `S` | What GRBL does | Percent |
|---|---|---|
| 0 | Off | 0 |
| Above 0, up to `$31` | Lowest power above zero: 1 of 255 steps | "lowest" (0.4%) |
| Between `$31` and `$30` | `step = 1 + floor((S − $31) × 254 / ($30 − $31))`, of 255 | `100 × (S − $31) / ($30 − $31)` |
| `$30` and above | Full power | 100 |
| Any, **also 0**, if `$30` ≤ `$31` | **Full power, also at standstill** (run, with `M4 S0`) | Job refused |

| | `$30=1000`, `$31=0` | `$30=10000`, `$31=0` | `$30=1000`, `$31=100` |
|---|---|---|---|
| `S500` | 50% | 5% | 44.4% |
| `S` needed for 50% | 500 | 5000 | 550 |

- `S` for a wanted percentage `p` above 0: `$31 + p × ($30 − $31) / 100`.
- **This is the share of time that the laser is switched on, not its optical power.** The real power of a laser module is not proportional to
  it in general, and a module may need a minimum before it emits anything.
- With `M4`, GRBL multiplies `S` by the actual speed divided by `F`, and applies `$31` afterwards. So the value holds only at full speed,
  and with `$31` above 0 the corners get at least the lowest power (run: `S50` gave 100 with `$31=100`).
- The power override scales `S` before this calculation. It is 100% after a reset.
- The 255 steps are those of the Arduino version. *Assumption:* the 32-bit firmware of the target machine uses the same straight line with
  other steps.

## What is sent

Before the header, send `$G` and remember the active coordinate system (`G54` to `G59`) for the stop sequence. Then:

1. **Header:** `G90 G21 G94 G17`, then `M5 S0`, then `G0`. The controller then has the same state as the parser at the start. The
   coordinate system is **not** changed, because the origin belongs to it.
2. **File:** `SerialData` of every command. Skip empty lines, comment-only lines and `%`. They count as done.
3. **Footer:** `M5`, `G90 G21`, `G0 X0 Y0`, `G4 P0.01`. GRBL answers `G4` only when all moves are done.
4. `Finishing` lasts until `G4` is answered **and** a later status says `Idle`. Then `Completed`.

`TrySend` checks every line with `GrblLine` (04). `GrblCheck` already refuses such lines, so finding one is an internal error: `Failed`.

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
5. Compare the machine position with the one of step 3. If `Hold:0` was seen and they differ by more than `PositionTolerance` (04):
   the position is doubtful. It is also doubtful without `Hold:0`, and after an alarm.
6. Every reset clears the `G92` offset **and goes back to `G54`.** As soon as the machine is `Idle`, **also if the position is doubtful (R17):** send the coordinate
   system from the start if it was not `G54`. If the work offset then still differs from the one at the start of the job by more than
   `PositionTolerance`: send `G21`, then `G92 X… Y… Z…` with *machine position − offset at the start*, both in mm, 3 decimals. Check the next
   `WCO`. Use the machine position reported **after** the reset.
7. **In `Alarm`, GRBL refuses `G92`.** Never send `$X` or `$H` by itself: that stays the decision of the user. Keep the origin of the start, say "The
   origin will be restored after unlocking or homing", and do step 6 when the machine is `Idle` again.
8. **If the position is doubtful, say so:** "The origin was restored, but the position may be wrong. Check it before the next job, or set the origin
   again." `PositionDoubtful` stays true until the user sets the origin or homes the machine, or connects again. It is never hidden.
9. **Nothing can be restored** without a greeting, without a reported position, if the offset at the start was not known, or if step 6 failed. Then:
   "The origin could not be restored. Set the origin again."

**Provisional:** the recommendation was to restore nothing if the position is doubtful, because a wrong origin looks right. The project owner
chose to restore it always, and wants to revisit this. See open question 3 in the [roadmap](../ROADMAP.md#open-questions-for-the-project-owner). Keep the
choice in one place in the code, so that it is easy to change.

**What a reset keeps** (run on 2027-01-01):

| | After `Hold:0`, then reset | Reset during a movement, or while jogging |
|---|---|---|
| State | `Idle` | `Alarm`, with `ALARM:3` before the greeting. `G21` gives `error:9`. |
| Machine position | The same to the last decimal, in `G0`, `G1` and `G2` | Still reported, but not reliable: the motors were stopped abruptly |
| Stored offsets `G54` to `G59` | Kept | Kept |
| `G92` | Cleared | Cleared |
| Active coordinate system | `G54`, also if it was `G55` | `G54` |

With these steps the offset came back exactly in 7 of 7 runs: stopped in `G0`, `G1` and `G2`, with `G55`, and with `$13=1`. This is simulation: only
the hardware test can show whether motors lose steps.

A second Stop during steps 1 and 2 goes to step 3 at once. **Reset** is a separate request: step 3 immediately, from every
phase, also without a job. Steps 4 to 9 follow it too. Without a job, "at the start" means the last values before the reset.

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
  `$G`, `G90G21G94G17`, `M5S0`, `G0`, `G1X1F600`, `G1X2`, `M5`, `G90G21`, `G0X0Y0`, `G4P0.01`, each with `\n`. `GrblCommand` removes the spaces.
- `error:20` for the third of five waiting lines: the message names the third.
- Stop during Running, Pausing, Paused, Resuming and Finishing. Stop twice. Stop when the controller never answers.
- Origin: machine at X30, offset 10 at the start, reset clears it → `G92X20.000Y…Z…` is sent. The same in inches: reported
  `MPos:1.1811`, offset `0.3937` → `G92X20.000…`, never `G92X0.787…`.
- Origin with `G55` at the start: `G55` is sent first, and `G92` only if the offset still differs.
- **Doubtful position:** after a changed machine position or without `Hold:0`, the origin is restored and `PositionDoubtful` is true. After `ALARM:3`
  nothing is sent until the user unlocks or homes; then the origin is restored. Setting the origin or homing ends the warning; unlocking does not.
- **No `G92` is sent** while in `Alarm`, without a greeting, without a position, and if the offset is unchanged. `$X` and `$H` are never sent by itself.
- The next `WCO` is not the expected one, or `G92` is answered with an error: `Stopped`, with "The origin could not be restored".
- The first status after the reset has no `WCO`: wait for one, up to 15 statuses. Never compare with the value from before the reset.
- Power: every cell of the tables in *Power in percent*; `$30=100` with `$31=100` and `$31=200` blocks; `$31` unknown blocks.
- A file with `G10 L2 P1 X0` or `G28.1`: nothing follows before its answer.
- Random test: 10,000 sequences of answers, delays, requests and failures with a fixed seed. Always: at most 127 unanswered
  bytes; no line after `Stopping`; it always reaches a final phase; at most one `~` per Resume.

## Tests with the simulated GRBL

`step.out` with `-r 0.01` records position and laser output over time. Run cases in parallel, each in its own folder.

| Case | Expected |
|---|---|
| `sailfish_point.nc` complete | `Completed`; machine at X0 Y0; no error; laser output 0 at the end |
| Pause at 5 places, wait 1 s, resume | Laser output 0 during the pause; same end; the path has no gap |
| Stop at 10 places | `Stopped`; `Idle`; laser 0; work position the same as before the reset, within 0.01 mm |
| Pause in the middle of `G0`, `G1`, `G2` and in a corner; 1 s; resume | `MPos` and `WCO` do not change during `Hold:0`; afterwards the end is the same as without a pause |
| Pause, then Stop | Position of `Hold:0` kept; origin restored |
| Stop in the middle of `G0`, `G1`, `G2`, with 10 more moves waiting | Machine position after the reset = the one at `Hold:0`; none of the waiting moves runs in the next 2 s |
| Origin by `G92` at X10 Y10; by `G10 L2 P1`; by both; in `G55` | Work offset after Stop = at the start, within `PositionTolerance`; stored offsets unchanged |
| The same four with `$13=1` | The same |
| The file changes the offset itself (`G92`, `G55`, `G10 L2 P1`) before Stop | The offset **of the start** is active again. `G10` has changed the stored value for good; the message says so. |
| After Stop: go to the origin, then run the same job again | It ends at the same machine position as the first time |
| Reset without a pause, during `G1` and during a jog | `Alarm`, `Failed` or no job; no `G92` and no `$X` by itself. After `$X` by the user: origin restored, `PositionDoubtful`, stored offsets unchanged |
| Reset while `Idle`, with a `G92` origin, without a job | Origin restored in the same way |
| Stop three times in a row, each after a new start | The origin does not drift: the difference after the third is not greater than after the first |
| `G1 X10 F600` / `G41` / `G1 X20`, sent past the start check | `Failed`, line 2, error 20 |
| `M0` in the file | Paused with its cause; continues after Resume |
| Simulator process ended in the middle | `Failed` within 1 s |
| `$32=0` | Start is refused |

## Result

Steps 1 to 8 are done, on macOS, 2027-01-01. **Nothing was tested on hardware:** no machine was connected and no real port was opened.

- **314 tests in `Protocol.Tests` passed,** 132 of them new. 17 use the simulated GRBL, 9 of them with whole jobs. Those 17 passed 3 times in a row.
- **The random test** runs 10,000 sequences. It found no line after a stop, no more than 127 unanswered bytes, and no job that did not end.
  It failed once: the test looked at the result while the connection was still delivering its last event. The test now waits; the code was right.
- **First run on Linux** (GitHub, commit `827b52d`): 313 of 314 passed. `StopThreeTimes` ended with the warning that the position may be wrong. The
  cause was the simulator, not the port. After the last step, GRBL waits 25 ms (`$1`) in an interrupt. The simulator slept 25 times there, which
  stopped its clock. On a busy computer that took more than 500 ms, so the runner rightly stopped waiting for `Hold:0`. The simulator now moves its
  clock forward instead. The 500 ms in `JobRunner.cs` are unchanged.
- **Second run on GitHub** (commit `52bb65b`): Linux and Windows passed, macOS failed. Its log was not read. Runs on a Mac with little processor time
  and a stress test found four more faults, all in the simulator, which runs GRBL's main program and its interrupts on two processors:

  | Fault | Effect | Now |
  |---|---|---|
  | The wait after an alarm was 500 short sleeps | The greeting came after up to 25 s instead of 0.5 s | Waits for the simulated clock |
  | Interrupts were switched on before the written bytes were visible (ARM only) | A line was garbled or lost | Memory barrier |
  | The main program could see a step interrupt half done | Parts of a movement were left out, without an error | No interrupts while segments are prepared |
  | The main program got no time to prepare the next segment | `Idle` in the middle of a movement, or GRBL waited forever | The step waits for it |

  None of these can happen on the controller, which has one processor.
- **Deliberate mistakes:** 19 in scratch copies of the code. 17 were found by a test. The other two change nothing, because another line has the same effect.
- **`sailfish_point.nc` complete:** `Completed`, back at X0 Y0, laser output 0, no error.
- **Position and origin:** every row of the table of simulated cases passes. "Stop at 10 places" became 5 places, each directly and after a pause.

What the plan left open or that was done differently:

| Subject | Now |
|---|---|
| End of the job | If the file selects another coordinate system or ends with `M2` or `M30`, the footer also has the system of the start: `G90G21G55`. Otherwise `G0 X0 Y0` would go to another origin, because `M2` goes back to `G54`. |
| Start | The first line of the header waits for `$G` **and** for a new status. So an origin that was set just before the start is the one that is restored. |
| A machine button resumes a paused job | The job goes on. Without more lines, the laser could stay on with `M3` when the buffer is empty. |
| `~` was lost | After 2 s, the job is `Paused` again. It is never sent twice for one Resume. |
| Pause or Stop just after Resume | A status from before the resume can still say `Hold:0`. It does not count for 250 ms. |
| `PositionDoubtful` | Part of `ControllerState`, so that the checks and the window see it. Homing ends it, and a single `G92` or `G10 L20` with X and Y. A `G92` in a file does not. |
| The user sets another origin before the old one is restored | The old one is forgotten |
| Reset without a job | The phase is `Stopping` for a moment and then the same as before |
| Stop or Reset that ends in `Alarm` | `Failed` |
| Controller does not answer, or restarts by itself | Nothing is sent later either: the origin is not restored |
| `GrblFile` | Also has `LineNumbers`, `Powers`, `MaxFeed` and `ControllerLines`, found while loading |
| R17 | The choice is one line: `MayRestore` in `JobRunner.cs` |

**Observed in the simulated GRBL:** after a pause, the laser is switched on with the first 0.01 s of the next movement, before the first step. During the
pause itself it was off in every run.

## Acceptance criteria

- [x] All tests pass; the ones with the simulator were really run on macOS, 3 times in a row.
- [x] No code path sends a line without the start checks, except single commands that the user gives.
- [x] The project owner has confirmed R5 to R9 and R16.
- [x] The project owner has decided R17: restore always, provisionally.
- [x] Position and origin: every row above passes, or the report names it.
- [x] The report says that nothing was tested on hardware.

## Traps

- Several `!` in a row are harmless. `~` in `Hold:1` can be lost, so wait for `Hold:0`.
- After `ALARM:1` or `ALARM:2`, GRBL accepts nothing but a reset, and after that `$X` or `$H`.
- The simulator carries out about 30 short lines per second, whatever its speed factor, so the sample takes 2 minutes. Use its speed factor 1 for tests that measure what happens **during**
  a pause or a stop.
