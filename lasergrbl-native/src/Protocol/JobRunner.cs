using Core.GCode;

namespace Protocol;

/// <summary>
/// Sends a file to the controller, and pauses, resumes and stops it. It is the only class that does so. It never resumes, unlocks,
/// homes or connects by itself. Every member can be called from any thread.
/// </summary>
/// <remarks>
/// Everything that happens goes through Post and is handled one after another, in the order of the connection's events. So the
/// fields need no lock. Requests of the user go first.
/// </remarks>
public sealed class JobRunner
{
    private static readonly TimeSpan PauseLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ResumeLimit = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HoldSilence = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan GreetingLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RestoreLimit = TimeSpan.FromSeconds(10);
    private const int MaxStatuses = 15;
    /// <summary>A status from before a resume can still arrive for this long.</summary>
    private static readonly TimeSpan OldStatus = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan RemainingAfter = TimeSpan.FromSeconds(10);

    private const string SwitchOff = "The controller did not confirm the stop. Switch off the laser at the machine.";
    private const string NotRestored = "The origin could not be restored. Set the origin again.";
    private const string RestoredLater = "The origin will be restored after unlocking or homing.";
    private const string RestoredWhenIdle = "The origin will be restored when the machine is idle.";
    private const string RestoredDoubtful = "The origin was restored, but the position may be wrong. Check it before the next job, or set the origin again.";
    private const string Doubtful = "The position may be wrong. Check it before the next job, or set the origin again.";

    /// <summary>
    /// R17: the origin is also restored if the position is doubtful. This is provisional. To restore nothing in that case, return !doubtful.
    /// </summary>
    private static bool MayRestore(bool doubtful) => true;

    private enum Step { None, Hold, Greeting, Position, Answer, SystemStatus, OffsetStatus }

    /// <summary>What a reset clears. Null: not known.</summary>
    private sealed record Origin(string? System, Vector3m? Offset);

    private readonly record struct Line(string Text, int Command);      //-1: not from the file

    private readonly GrblConnection mConnection;
    private readonly TimeProvider mTime;
    private readonly ITimer mTimer;
    private readonly Queue<Action> mRequests = new(), mEvents = new();
    private bool mBusy;

    private ControllerState mState;
    private long mLastStatus;
    private volatile JobProgress mProgress = JobProgress.None;
    private long mLastProgress;

    //The job
    private JobPhase mPhase;
    private long mPhaseStart;
    private TimeSpan mWorked;
    private JobLease? mLease;
    private int mTicket;                    //changes when old answers no longer matter
    private GrblCommand[] mCommands = [];
    private int[] mLineNumbers = [];
    private TimeSpan mEstimate;
    private string[] mHeader = [], mFooter = [];
    private int mHeaderNext, mCommandNext, mFooterNext, mAnswered;
    private readonly Queue<Line> mUnanswered = new();
    private Line mLastAnswered;
    private bool mReady, mStateRead, mAllAnswered, mStoresOrigin;
    private int mStartStatuses;
    private long mResumed;
    private string? mMessage, mOriginMessage;
    private int? mFailedLine;

    //The stop sequence
    private Step mStep;
    private long mStepStart;
    private int mStatuses, mRestarts;
    private JobPhase mOutcome;
    private Origin? mOrigin;                //at the start of the job
    private Origin? mPending;               //to be restored when the machine is idle again
    private int mPendingChanges;
    private Origin mTarget = new(null, null);
    private Vector3m? mBefore;
    private bool mStill, mResetSent, mDoubt;

    /// <param name="connection">It must be used for the whole life of the connection, because an origin can be restored long after a stop.</param>
    public JobRunner(GrblConnection connection, TimeProvider time)
    {
        mConnection = connection;
        mTime = time;
        mTimer = time.CreateTimer(_ => Post(mEvents, OnTick), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        mState = connection.State;
        connection.StateChanged += state => Post(mEvents, () => OnState(state));
        connection.Traffic += line =>
        {
            //There is no line that it could answer, so the counting is wrong
            if (line.Note == TrafficNote.Unexpected && GrblResponseParser.Parse(line.Text) is GrblResponse.Ok or GrblResponse.Error)
                Post(mEvents, OnExtraAnswer);
        };
    }

    public JobProgress Progress => mProgress;

    /// <summary>Raised on any thread, at once for a new phase or message and otherwise at most 10 times per second. Handlers must be quick.</summary>
    public event Action<JobProgress>? ProgressChanged;

    //---------- Requests ----------

    /// <summary>Starts a job. The warnings of <see cref="JobCheck"/> are for the caller to show before.</summary>
    /// <returns>Why it did not start. Empty if it did.</returns>
    public IReadOnlyList<JobIssue> Start(GrblFile file)
    {
        JobIssue[] issues = [.. JobCheck.Check(file, mConnection.State).Where(i => i.Blocks)];
        if (issues.Length > 0) return issues;
        if (mProgress.IsActive) return [new JobIssue(true, "Another job is not finished.")];
        if (mPending != null) return [new JobIssue(true, "The origin from before the last stop is not restored yet.")];
        if (mConnection.TryBeginJob() is not { } lease) return [new JobIssue(true, "Another command is not finished.")];

        int statuses = mConnection.State.StatusCount;
        GrblCommand[] commands = [.. file.Commands];
        int[] lineNumbers = [.. file.LineNumbers];
        TimeSpan estimate = file.EstimatedTime;
        Post(mRequests, () => Begin(lease, commands, lineNumbers, estimate, statuses));
        return [];
    }

    public void Pause() => Post(mRequests, () =>
    {
        if (mPhase is not (JobPhase.Running or JobPhase.Finishing or JobPhase.Resuming)) return;
        mMessage = null;
        mConnection.SendRealtime(RealtimeCommand.Hold);
        SetPhase(JobPhase.Pausing);
    });

    public void Resume() => Post(mRequests, () =>
    {
        if (mPhase != JobPhase.Paused) return;
        if (!CanResume)
        {
            mMessage = mState.Machine == MachineState.Door ? "The job cannot go on while the safety door is open." : "The machine has not stopped yet. Try again.";
            Report(true);
            return;
        }
        mMessage = null;
        mResumed = Now;
        mConnection.SendRealtime(RealtimeCommand.Resume);
        SetPhase(JobPhase.Resuming);
    });

    /// <summary>Pauses, resets and restores the origin. A second call does not wait for the machine to stand still.</summary>
    public void Stop() => Post(mRequests, () =>
    {
        if (mPhase == JobPhase.Stopping)
        {
            if (mStep == Step.Hold) SendReset();
        }
        else if (IsActive) BeginStop(JobPhase.Stopped, null, null);
    });

    /// <summary>Resets the controller at once, with or without a job, and restores the origin. During a movement the position can be lost.</summary>
    public void Reset() => Post(mRequests, () =>
    {
        if (mPhase == JobPhase.Stopping || mStep != Step.None)
        {
            SendReset();
            return;
        }
        if (!IsActive && (mState.Phase is not (ConnectionPhase.Ready or ConnectionPhase.NotResponding) || mState.Compatibility != ControllerCompatibility.Supported))
        {
            mConnection.SendRealtime(RealtimeCommand.Reset);
            return;
        }
        if (IsActive) BeginSequence(JobPhase.Stopped, null, null);
        else BeginSequence(mPhase, mMessage, mFailedLine);
        SendReset();
    });

    //---------- Order ----------

    private void Post(Queue<Action> queue, Action action)
    {
        lock (mEvents)
        {
            queue.Enqueue(action);
            if (mBusy) return;
            mBusy = true;
        }
        try
        {
            while (true)
            {
                Action? next;
                lock (mEvents)
                {
                    if (!mRequests.TryDequeue(out next) && !mEvents.TryDequeue(out next))
                    {
                        mBusy = false;
                        return;
                    }
                }
                next();
            }
        }
        catch
        {
            lock (mEvents) mBusy = false;
            throw;
        }
    }

    private long Now => mTime.GetTimestamp();

    private bool IsActive => mPhase is not (JobPhase.Idle or JobPhase.Completed or JobPhase.Stopped or JobPhase.Failed);

    private static bool Works(JobPhase phase) => phase is JobPhase.Running or JobPhase.Finishing or JobPhase.Pausing or JobPhase.Resuming;

    private void SetPhase(JobPhase phase)
    {
        if (Works(mPhase)) mWorked += mTime.GetElapsedTime(mPhaseStart);
        mPhase = phase;
        mPhaseStart = Now;
        UpdateTimer();
        Report(true);
    }

    private void UpdateTimer()
    {
        bool needed = mStep != Step.None || mPhase is JobPhase.Pausing or JobPhase.Resuming;
        mTimer.Change(needed ? Tick : Timeout.InfiniteTimeSpan, needed ? Tick : Timeout.InfiniteTimeSpan);
    }

    private void Report(bool always)
    {
        TimeSpan elapsed = mWorked + (Works(mPhase) ? mTime.GetElapsedTime(mPhaseStart) : TimeSpan.Zero);
        string? message = mOriginMessage == null ? mMessage : mMessage == null ? mOriginMessage : mMessage + " " + mOriginMessage;
        mProgress = new JobProgress(mPhase, mCommandNext, mAnswered, mCommands.Length, elapsed, Remaining(elapsed), message, mFailedLine);
        if (!always && mTime.GetElapsedTime(mLastProgress) < ProgressInterval) return;
        mLastProgress = Now;
        ProgressChanged?.Invoke(mProgress);
    }

    private TimeSpan? Remaining(TimeSpan elapsed)
    {
        if (!IsActive || mAnswered == 0 || elapsed < RemainingAfter) return null;
        TimeSpan done = mCommands[mAnswered - 1].TimeOffset;
        if (done <= TimeSpan.Zero || done < mEstimate / 100) return null;
        double seconds = (mEstimate - done).TotalSeconds * (elapsed / done);
        return seconds < TimeSpan.MaxValue.TotalSeconds ? TimeSpan.FromSeconds(seconds) : null;
    }

    //---------- Sending ----------

    private void Begin(JobLease lease, GrblCommand[] commands, int[] lineNumbers, TimeSpan estimate, int statuses)
    {
        mLease = lease;
        mCommands = commands;
        mLineNumbers = lineNumbers;
        mEstimate = estimate;
        mHeaderNext = mCommandNext = mFooterNext = mAnswered = 0;
        mUnanswered.Clear();
        mLastAnswered = new Line("", -1);
        mReady = mStateRead = mAllAnswered = mStoresOrigin = false;
        mStartStatuses = statuses;
        mWorked = TimeSpan.Zero;
        mMessage = mOriginMessage = null;
        mFailedLine = null;
        mOrigin = mPending = null;
        mStep = Step.None;
        mTicket++;
        mHeader = ["G90G21G94G17", "M5S0", "G0"];
        SetPhase(JobPhase.Running);

        int ticket = mTicket;
        if (!lease.TrySend("$G", result => Post(mEvents, () =>
        {
            if (ticket != mTicket || result.Outcome != CommandOutcome.Answered) return;
            if (result.Response is GrblResponse.Error error) BeginStop(JobPhase.Failed, "The controller did not say how it is set up: " + GrblTexts.Error(error.Code) + ".", null);
            mStateRead = true;
            PrepareToSend();
        })))
            BeginStop(JobPhase.Failed, "The controller did not accept the job.", null);
        else mConnection.SendRealtime(RealtimeCommand.StatusQuery);
    }

    //The user may have set the origin just before the start. Only a status that arrives now surely shows it
    private void PrepareToSend()
    {
        if (mReady || !mStateRead || mState.StatusCount <= mStartStatuses || mPhase == JobPhase.Stopping) return;
        mReady = true;
        mOrigin = CurrentOrigin();
        string system = mOrigin.System ?? "G54";
        //The end must be at the origin of the start, also if the file selects another coordinate system or ends with M2
        bool changed = mCommands.Any(c => GrblLine.Kind(c.SerialData).System is { } other && other != system);
        mFooter = ["M5", "G90G21" + (changed ? system : ""), "G0X0Y0", "G4P0.01"];
        SendLines();
    }

    private Origin CurrentOrigin() => new(mState.CoordinateSystem, mState.WorkOffset);

    private void SendLines()
    {
        while (mReady && mPhase is JobPhase.Running or JobPhase.Finishing && NextLine() is { } line)
        {
            if (GrblLine.Problem(line.Text, mState.ReceiveBuffer) is { } problem)
            {
                BeginStop(JobPhase.Failed, $"{Name(line)} cannot be sent: {problem}", line);
                return;
            }
            int ticket = mTicket;
            if (!mLease!.TrySend(line.Text, result => Post(mEvents, () => OnAnswer(ticket, result)))) return;
            mUnanswered.Enqueue(line);
            if (mHeaderNext < mHeader.Length) mHeaderNext++;
            else if (line.Command >= 0) mCommandNext++;
            else mFooterNext++;
        }
    }

    private Line? NextLine()
    {
        if (mHeaderNext < mHeader.Length) return new Line(mHeader[mHeaderNext], -1);
        while (mCommandNext < mCommands.Length && !JobCheck.IsSent(mCommands[mCommandNext])) mCommandNext++;
        if (mCommandNext < mCommands.Length) return new Line(mCommands[mCommandNext].SerialData.TrimEnd('\n'), mCommandNext);
        if (mPhase == JobPhase.Running) SetPhase(JobPhase.Finishing);
        return mFooterNext < mFooter.Length ? new Line(mFooter[mFooterNext], -1) : null;
    }

    private void OnAnswer(int ticket, CommandResult result)
    {
        //Without an answer, the state says why
        if (ticket != mTicket || result.Outcome != CommandOutcome.Answered) return;
        Line line = mUnanswered.Dequeue();
        if (result.Response is GrblResponse.Error error)
        {
            string reason = error.Code == 0 ? error.Text : FormattableString.Invariant($"error {error.Code}, {GrblTexts.Error(error.Code)}");
            BeginStop(JobPhase.Failed, $"{Name(line)} was refused: {reason}. {Later(mUnanswered.Count)}", line);
            return;
        }
        mLastAnswered = line;
        if (line.Command >= 0)
        {
            mAnswered = line.Command + 1;
            mStoresOrigin |= GrblLine.Kind(line.Text) is { Alone: true, ChangesOrigin: true };
        }
        else if (mCommandNext == mCommands.Length && mUnanswered.All(l => l.Command < 0) && mFooterNext > 0) mAnswered = mCommands.Length;
        mAllAnswered = mUnanswered.Count == 0 && mFooterNext == mFooter.Length;
        SendLines();
        Report(false);
    }

    private void OnExtraAnswer()
    {
        if (IsActive && mPhase != JobPhase.Stopping)
            BeginStop(JobPhase.Failed, "The controller gave more answers than it got lines. " + Where(), Current);
    }

    //---------- State ----------

    private bool CanResume => mState is { Machine: MachineState.Hold or MachineState.Door, SubState: 0 or null };

    /// <summary>The machine does not move, so a reset loses no steps.</summary>
    private bool StandsStill => mState is { Machine: MachineState.Hold, SubState: 0 or null } or { Machine: MachineState.Door, SubState: 0 or 1 };

    private void OnState(ControllerState state)
    {
        bool restarted = state.Restarts != mState.Restarts, status = state.StatusCount != mState.StatusCount;
        mState = state;
        if (status) mLastStatus = Now;

        if (state.Phase is ConnectionPhase.Disconnected or ConnectionPhase.Failed)
        {
            mPending = null;
            if (IsActive) FailNow($"{state.Failure ?? "The connection was closed."} {Where()} The machine may still finish moves that it has already received. Use the switch on the machine if the laser is on.");
            else if (mStep != Step.None) EndSequence(NotRestored);
        }
        else if (mStep != Step.None)
        {
            if (status) mStatuses++;
            if (restarted && mStep > Step.Greeting) GoTo(Step.Position);      //it was reset again, so everything is lost again
            Continue();
        }
        else if (!IsActive) RestorePending(status);
        else if (restarted)
        {
            MarkDoubtful();
            FailNow($"The controller restarted. {Where()} {NotRestored}");
        }
        else if (state.Phase == ConnectionPhase.NotResponding)
        {
            mConnection.SendRealtime(RealtimeCommand.Hold);
            mConnection.SendRealtime(RealtimeCommand.Reset);
            MarkDoubtful();
            FailNow($"The controller does not answer any more. {Where()} A stop was sent, but not confirmed. Switch off the laser at the machine. {NotRestored}");
        }
        else if (state.Machine == MachineState.Alarm)
        {
            MarkDoubtful();
            Postpone(mOrigin ?? CurrentOrigin());
            mOriginMessage = RestoredLater;
            string alarm = state.AlarmCode is { } code ? FormattableString.Invariant($"alarm {code}, {GrblTexts.Alarm(code)}") : "alarm";
            FailNow($"The machine stopped: {alarm}. {Where()}");
        }
        else if (status) OnStatus();
    }

    private void OnStatus()
    {
        switch (mPhase)
        {
            case JobPhase.Running or JobPhase.Finishing when mState.Machine is MachineState.Hold or MachineState.Door:
                mMessage = mState.Machine == MachineState.Door ? "The safety door is open." : "The file has a pause, or the pause button of the machine was pressed.";
                SetPhase(JobPhase.Paused);
                break;
            case JobPhase.Running:
                PrepareToSend();
                break;
            case JobPhase.Finishing when mAllAnswered && mState.Machine == MachineState.Idle:
                mAnswered = mCommands.Length;
                End(JobPhase.Completed);
                break;
            case JobPhase.Pausing when StandsStill && IsNewStatus:
                if (mState.Machine == MachineState.Door) mMessage = "The safety door is open.";
                SetPhase(JobPhase.Paused);
                break;
            //When paused, a button of the machine has resumed it. Without more lines the laser could stay on at the end of the buffer
            case JobPhase.Resuming or JobPhase.Paused when mState.Machine is MachineState.Run or MachineState.Idle:
                mMessage = null;
                SetPhase(JobPhase.Running);
                PrepareToSend();
                SendLines();
                break;
        }
        if (IsActive) Report(false);
    }

    private bool IsNewStatus => mResumed == 0 || mTime.GetElapsedTime(mResumed) >= OldStatus;

    private void OnTick()
    {
        TimeSpan time = mTime.GetElapsedTime(mPhaseStart);
        if (mStep != Step.None) Continue();
        else if (mPhase == JobPhase.Pausing && time >= PauseLimit)
            BeginStop(JobPhase.Failed, "The machine did not confirm the pause. " + Where(), Current);
        else if (mPhase == JobPhase.Resuming && time >= ResumeLimit && StandsStill)
        {
            mMessage = "The machine is still paused.";
            SetPhase(JobPhase.Paused);
        }
        if (mStep == Step.Hold) mConnection.SendRealtime(RealtimeCommand.StatusQuery);
    }

    //---------- Ending ----------

    private string Name(Line line)
    {
        if (line.Command < 0) return $"The line {line.Text}, which is not from the file,";
        string text = mCommands[line.Command].Command;
        return LineNumber(line) is { } number ? FormattableString.Invariant($"Line {number} ({text})") : $"The line {text}";
    }

    private int? LineNumber(Line line) => line.Command >= 0 && line.Command < mLineNumbers.Length ? mLineNumbers[line.Command] : null;

    /// <summary>The line that GRBL works on, as far as its answers show it.</summary>
    private Line Current => mUnanswered.TryPeek(out Line line) ? line : mLastAnswered;

    private string Where()
    {
        if (Current.Text.Length == 0) return "Nothing of the file was sent.";
        return $"{Name(Current)} was the last one that is known to have been reached. {Later(Math.Max(0, mUnanswered.Count - 1))}";
    }

    private static string Later(int count)
    { return count == 0 ? "No line after it was sent." : FormattableString.Invariant($"Up to {count} lines after it may have been carried out."); }

    /// <summary>Ends the job without the stop sequence, because GRBL has stopped or cannot be reached.</summary>
    private void FailNow(string message)
    {
        mMessage = message;
        mFailedLine = LineNumber(Current);
        mStep = Step.None;
        End(JobPhase.Failed);
    }

    private void End(JobPhase phase)
    {
        mTicket++;
        mUnanswered.Clear();
        mLease?.Dispose();
        mLease = null;
        SetPhase(phase);
    }

    private void MarkDoubtful()
    {
        mDoubt = true;
        mConnection.MarkPositionDoubtful();
    }

    //---------- Stop sequence ----------

    private void BeginStop(JobPhase outcome, string? message, Line? failed)
    {
        mConnection.SendRealtime(RealtimeCommand.Hold);
        BeginSequence(outcome, message, failed is { } line ? LineNumber(line) : null);
        Continue();
    }

    private void BeginSequence(JobPhase outcome, string? message, int? failedLine)
    {
        mTarget = (IsActive ? mOrigin : mPending) ?? CurrentOrigin();
        mPending = null;
        mStoresOrigin &= IsActive;
        mOutcome = outcome;
        mMessage = message;
        mOriginMessage = null;
        mFailedLine = failedLine;
        mTicket++;
        mUnanswered.Clear();
        mResetSent = mDoubt = mStill = false;
        mBefore = null;
        mStep = Step.Hold;
        mStepStart = Now;
        SetPhase(JobPhase.Stopping);
    }

    private void GoTo(Step step)
    {
        mStep = step;
        mStepStart = Now;
        mStatuses = 0;
    }

    private void SendReset()
    {
        if (!mResetSent)
        {
            mResetSent = true;
            mBefore = mState.MachinePosition;
            mStill = mState.Machine == MachineState.Idle || (StandsStill && IsNewStatus);
        }
        mTicket++;
        mRestarts = mState.Restarts;
        GoTo(Step.Greeting);
        mConnection.SendRealtime(RealtimeCommand.Reset);
    }

    /// <summary>Goes on with the stop sequence if what it waits for has happened.</summary>
    private void Continue()
    {
        TimeSpan time = mTime.GetElapsedTime(mStepStart);
        switch (mStep)
        {
            case Step.Hold:
                TimeSpan silent = mTime.GetElapsedTime(Math.Max(mStepStart, mLastStatus));
                if ((StandsStill && IsNewStatus) || mState.Machine == MachineState.Alarm || time >= HoldLimit || silent >= HoldSilence) SendReset();
                break;

            case Step.Greeting:
                if (mState.Machine == MachineState.Alarm) mStill = false;
                if (mState.Restarts != mRestarts)
                {
                    GoTo(Step.Position);
                    goto case Step.Position;
                }
                if (time >= GreetingLimit)
                {
                    MarkDoubtful();
                    mOutcome = JobPhase.Failed;
                    EndSequence(SwitchOff + " " + NotRestored);
                }
                break;

            case Step.Position:
                if (mStatuses > 0 && mState.Phase == ConnectionPhase.Ready) CheckPosition();
                else if (time >= RestoreLimit) GiveUp();
                break;

            case Step.Answer:
                if (mState.Machine == MachineState.Alarm || time >= RestoreLimit) GiveUp();
                break;

            case Step.SystemStatus:
                if (mStatuses > 0) RestoreOffset();
                else if (time >= RestoreLimit) GiveUp();
                break;

            case Step.OffsetStatus:
                if (mStatuses > 0 && IsRestored) EndSequence(null);
                else if (mStatuses >= MaxStatuses || time >= RestoreLimit) GiveUp();
                break;
        }
    }

    private void CheckPosition()
    {
        bool idle = mState.Machine == MachineState.Idle;
        bool known = mState.MachinePosition != null && mState.WorkOffset != null;
        if (!known && mStatuses < MaxStatuses) return;

        bool moved = mBefore is { } before && mState.MachinePosition is { } after && !AreSame(before, after);
        if (!mStill || moved || mBefore == null || mState.Machine == MachineState.Alarm) MarkDoubtful();

        if (!idle)
        {
            if (mTarget.Offset == null) GiveUp();
            else
            {
                Postpone(mTarget);
                if (mState.Machine == MachineState.Alarm && mOutcome == JobPhase.Stopped) mOutcome = JobPhase.Failed;
                EndSequence(mState.Machine == MachineState.Alarm ? RestoredLater : RestoredWhenIdle);
            }
        }
        else if (!known || mTarget.Offset == null) GiveUp();
        else if (!MayRestore(mDoubt)) EndSequence(Doubtful);
        else Restore();
    }

    private bool AreSame(Vector3m a, Vector3m b)
    {
        decimal limit = mState.PositionTolerance;
        return Math.Abs(a.X - b.X) <= limit && Math.Abs(a.Y - b.Y) <= limit && Math.Abs(a.Z - b.Z) <= limit;
    }

    private bool IsRestored => mState.WorkOffset is { } offset && AreSame(offset, mTarget.Offset!.Value);

    private void Restore()
    {
        mLease ??= mConnection.TryBeginJob();
        if (mLease == null)                 //another command is not answered yet
        {
            if (mTime.GetElapsedTime(mStepStart) >= RestoreLimit) GiveUp();
            return;
        }
        if (mTarget.System is { } system && system != mState.CoordinateSystem) SendOwn([system], () => GoTo(Step.SystemStatus));
        else RestoreOffset();
    }

    private void RestoreOffset()
    {
        if (IsRestored) EndSequence(null);
        else if (mState.Machine != MachineState.Idle || mState.MachinePosition is not { } position) GiveUp();
        else
        {
            Vector3m work = position - mTarget.Offset!.Value;
            SendOwn(["G21", FormattableString.Invariant($"G92X{work.X:0.000}Y{work.Y:0.000}Z{work.Z:0.000}")], () => GoTo(Step.OffsetStatus));
        }
    }

    private void SendOwn(string[] lines, Action done)
    {
        GoTo(Step.Answer);
        int ticket = ++mTicket;
        int left = lines.Length;
        foreach (string line in lines)
        {
            bool sent = mLease!.TrySend(line, result => Post(mEvents, () =>
            {
                if (ticket != mTicket || result.Outcome != CommandOutcome.Answered) return;
                if (result.Response is not GrblResponse.Ok) GiveUp();
                else if (--left == 0) done();
            }));
            if (sent) continue;
            GiveUp();
            return;
        }
    }

    private void GiveUp() => EndSequence(NotRestored);

    /// <param name="message">About the origin. Null: it is as before.</param>
    private void EndSequence(string? message)
    {
        mOriginMessage = message ?? (mState.PositionDoubtful || mDoubt ? RestoredDoubtful : null);
        if (mStoresOrigin) mOriginMessage = (mOriginMessage + " The file has changed a stored origin with G10. That change stays.").Trim();
        mStep = Step.None;
        End(mPhase == JobPhase.Stopping ? mOutcome : mPhase);
    }

    private void Postpone(Origin origin)
    {
        mPending = origin;
        mPendingChanges = mState.OriginChanges;
    }

    private void RestorePending(bool status)
    {
        if (mPending == null) return;
        if (mState.OriginChanges != mPendingChanges)        //the user has decided otherwise
        {
            mPending = null;
            mOriginMessage = null;
            Report(true);
        }
        else if (status && mState is { Phase: ConnectionPhase.Ready, Machine: MachineState.Idle, MachinePosition: not null, WorkOffset: not null })
        {
            if (mPending.Offset == null || !MayRestore(true))
            {
                mPending = null;
                mOriginMessage = NotRestored;
                Report(true);
                return;
            }
            mLease = mConnection.TryBeginJob();
            if (mLease == null) return;     //with the next status
            mTarget = mPending;
            mPending = null;
            mDoubt = mState.PositionDoubtful;
            GoTo(Step.Position);
            UpdateTimer();
            Restore();
        }
    }
}
