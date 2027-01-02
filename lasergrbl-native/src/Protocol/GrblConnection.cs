using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Protocol;

/// <summary>
/// A connection to a GRBL controller over any stream. It sends lines, matches the answers to them and keeps the state.
/// Every member can be called from any thread. Events come one after another, in the right order, and never inside a lock.
/// </summary>
/// <remarks>
/// GRBL's answers have no number: each ok or error belongs to the oldest line that was sent. So a line keeps its place until it is
/// answered or GRBL restarts, also if its caller has stopped waiting.
/// Locks: mWriteLock is held while writing, and is always taken before mLock, which protects everything else.
/// </remarks>
public sealed class GrblConnection : IDisposable
{
    private static readonly TimeSpan GreetingWait = TimeSpan.FromSeconds(2);
    private const int MaxResets = 4;
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SettleSilence = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan MaxSettleTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(5);
    private const int MaxUnknownGreeting = 200;
    private const int MaxReceivedLine = 4096;

    private enum Stage { None, WaitForGreeting, Settle, Query }

    private sealed class Command(string text, LineKind kind, TimeSpan timeout)
    {
        public readonly string Text = text;
        public readonly LineKind Kind = kind;
        public readonly TimeSpan Timeout = timeout;
        public readonly TaskCompletionSource<CommandResult> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>For our own queries. Called inside the lock.</summary>
        public Action<CommandResult>? Done;
        /// <summary>For lines of a job. Raised like an event, so that it keeps its place among them.</summary>
        public Action<CommandResult>? Answered;
        public bool Finished;
        public bool Overdue;
        public bool Restarts = kind.Restores;
        public ITimer? Timer;
        public CancellationTokenRegistration Cancellation;
        /// <summary>The bytes that it takes in GRBL's buffer, with its line end.</summary>
        public int Length => Text.Length + 1;
    }

    private readonly Stream mStream;
    private readonly TimeProvider mTime;
    private readonly object mWriteLock = new();
    private readonly object mLock = new();

    private volatile ControllerState mState = ControllerState.Initial;
    private readonly LinkedList<Command> mWaiting = new();
    private readonly LinkedList<Command> mSent = new();
    private int mUnanswered;                //bytes
    private JobLease? mJob;
    private bool mStarted, mClosed, mDisposed;

    private readonly Queue<Action> mCompletions = new();
    private readonly Queue<Action> mEvents = new();
    private bool mRaising;

    private Stage mStage;
    private int mStageNumber;               //changes whenever connecting starts again, so that old answers are ignored
    private long mStageStart, mStageDue, mLastLine;
    private int mResets;
    private string mUnknownText = "";
    private ITimer? mStageTimer;
    private TaskCompletionSource? mConnecting;
    private CancellationTokenRegistration mConnectCancellation;

    private bool mAwaitingGreeting;         //a restart was caused by us; what is sent before its greeting would be lost
    private bool mReadAgainAfterGreeting;
    private readonly List<string> mMissing = [];    //queries that were not answered while connecting

    private ITimer? mStatusTimer;
    private long mLastStatus;

    public GrblConnection(Stream stream, TimeProvider time)
    {
        mStream = stream;
        mTime = time;
    }

    public ControllerState State => mState;

    public event Action<ControllerState>? StateChanged;

    /// <summary>Everything that is sent and received.</summary>
    public event Action<TrafficLine>? Traffic;

    //---------- Connecting ----------

    /// <summary>Finds the controller and reads its settings. Cancelling closes the connection.</summary>
    /// <exception cref="IOException">Nothing answered, or the stream ended.</exception>
    /// <exception cref="OperationCanceledException">Cancelled, or disposed meanwhile.</exception>
    public Task ConnectAsync(CancellationToken cancel = default)
    {
        Task task;
        lock (mLock)
        {
            ObjectDisposedException.ThrowIf(mDisposed, this);
            if (mStarted) throw new InvalidOperationException("A connection can only be used once.");
            mStarted = true;
            mConnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            task = mConnecting.Task;
            Change(mState with { Phase = ConnectionPhase.Connecting });
            mStageTimer = mTime.CreateTimer(_ => OnStageTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            mStatusTimer = mTime.CreateTimer(_ => OnStatusTimer(), null, StatusInterval, StatusInterval);
            WaitForGreeting();
        }
        CancellationTokenRegistration registration = cancel.Register(Dispose);
        lock (mLock)
        {
            if (mConnecting == null) registration.Unregister();
            else mConnectCancellation = registration;
        }
        new Thread(ReadAll) { IsBackground = true, Name = "GRBL reader" }.Start();
        Flush();
        return task;
    }

    private void WaitForGreeting()
    {
        mStageNumber++;
        mStage = Stage.WaitForGreeting;
        mResets = 0;
        mUnknownText = "";
        SetStageTimer(GreetingWait);
    }

    private void Settle()
    {
        mStageNumber++;
        mStage = Stage.Settle;
        mStageStart = mLastLine = mTime.GetTimestamp();
        Change(mState with { Phase = ConnectionPhase.Connecting });
        SetStageTimer(SettleTime);
    }

    private void SetStageTimer(TimeSpan delay)
    {
        if (delay < TimeSpan.FromMilliseconds(1)) delay = TimeSpan.FromMilliseconds(1);
        mStageDue = mTime.GetTimestamp() + (long)(delay.TotalSeconds * mTime.TimestampFrequency);
        mStageTimer!.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void OnStageTimer()
    {
        bool reset = false;
        string? failure = null;
        lock (mLock)
        {
            if (mClosed || mStage is Stage.None or Stage.Query) return;
            TimeSpan early = mTime.GetElapsedTime(mTime.GetTimestamp(), mStageDue);
            if (early > TimeSpan.Zero)
                SetStageTimer(early);
            else if (mStage == Stage.Settle)
            {
                TimeSpan silent = mTime.GetElapsedTime(mLastLine);
                if (silent >= SettleSilence || mTime.GetElapsedTime(mStageStart) >= MaxSettleTime) StartQueries();
                else SetStageTimer(SettleSilence - silent);
            }
            else if (mResets < MaxResets)
            {
                mResets++;
                reset = true;
                SetStageTimer(GreetingWait);
            }
            else if (mUnknownText.Length == 0)
                failure = "The controller does not answer. Check the port and the baud rate, and that the controller is switched on.";
            else
            {
                Change(mState.Restarted(mUnknownText));
                Settle();
            }
        }
        if (reset) lock (mWriteLock) WriteRealtime(RealtimeCommand.Reset);
        if (failure != null) Close(failure);
        Pump();
    }

    private void StartQueries()
    {
        mStage = Stage.Query;
        mAwaitingGreeting = false;
        mMissing.Clear();
        Query(["$I", "$$", "$G", "$#"], 0, mStageNumber);
    }

    private void Query(string[] lines, int index, int stageNumber)
    {
        //$I can show that the controller is not what its greeting says
        if (index == lines.Length || (index > 0 && mState.Compatibility != ControllerCompatibility.Supported))
        {
            mStage = Stage.None;
            mLastStatus = mTime.GetTimestamp();
            Change(mState with { Phase = ConnectionPhase.Ready });
            FinishConnecting(c => c.TrySetResult());
            return;
        }
        AddOwn(lines[index], result =>
        {
            if (stageNumber != mStageNumber || mClosed) return;
            if (result.Response is not GrblResponse.Ok) mMissing.Add(lines[index]);
            Query(lines, index + 1, stageNumber);
        });
    }

    private void AddOwn(string line, Action<CommandResult> done)
    {
        var command = new Command(line, GrblLine.Kind(line), QueryTimeout) { Done = done };
        if (mState.CommandOverdue) Finish(command, CommandOutcome.NotSent, CommandFailure.CommandOverdue);
        else mWaiting.AddLast(command);
    }

    private void FinishConnecting(Action<TaskCompletionSource> finish)
    {
        if (mConnecting is not { } connecting) return;
        mConnecting = null;
        mConnectCancellation.Unregister();
        mCompletions.Enqueue(() => finish(connecting));
    }

    //---------- Sending ----------

    /// <summary>
    /// Sends a line and waits for its answer. Cancelling or a timeout ends only the waiting: a line that was sent may still be carried out.
    /// The time starts when the line is sent.
    /// </summary>
    /// <exception cref="ArgumentException">The line breaks the rules of <see cref="GrblLine"/>. Nothing else throws.</exception>
    public Task<CommandResult> SendAsync(string line, TimeSpan timeout, CancellationToken cancel = default)
    {
        if (timeout <= TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan) throw new ArgumentOutOfRangeException(nameof(timeout));
        if (GrblLine.Problem(line, mState.ReceiveBuffer) is { } problem) throw new ArgumentException(problem, nameof(line));

        var command = new Command(line, GrblLine.Kind(line), timeout);
        lock (mLock)
        {
            if (Refusal(command.Kind) is { } refusal) Finish(command, CommandOutcome.NotSent, refusal);
            else if (cancel.IsCancellationRequested) Finish(command, CommandOutcome.NotSent, CommandFailure.Cancelled);
            else mWaiting.AddLast(command);
        }
        if (cancel.CanBeCanceled)
        {
            CancellationTokenRegistration registration = cancel.Register(() => Cancel(command));
            lock (mLock)
            {
                if (command.Finished) registration.Unregister();
                else command.Cancellation = registration;
            }
        }
        Pump();
        return command.Completion.Task;
    }

    private CommandFailure? Refusal(LineKind kind)
    {
        if (!mStarted || mClosed) return CommandFailure.Disconnected;
        if (mJob != null) return CommandFailure.JobActive;
        if (mAwaitingGreeting) return CommandFailure.ControllerRestarted;
        if (mState.CommandOverdue) return CommandFailure.CommandOverdue;
        if (mState.Phase != ConnectionPhase.Ready) return CommandFailure.NotAllowed;
        if (mState.Compatibility != ControllerCompatibility.Supported) return kind.OnlyReads ? null : CommandFailure.NotAllowed;
        if (kind.Moves && mState.Settings.ReportsInches == null) return CommandFailure.NotAllowed;
        return null;
    }

    private void Cancel(Command command)
    {
        lock (mLock)
        {
            if (command.Finished) return;
            bool waiting = mWaiting.Remove(command);
            Finish(command, waiting ? CommandOutcome.NotSent : CommandOutcome.NoAnswer, CommandFailure.Cancelled);
        }
        Pump();
    }

    private void OnTimeout(Command command)
    {
        lock (mLock)
        {
            if (mClosed || !mSent.Contains(command)) return;
            command.Overdue = true;
            Change(mState with { CommandOverdue = true });
            Finish(command, CommandOutcome.NoAnswer, CommandFailure.TimedOut);
            EndWaiting(CommandFailure.CommandOverdue);
        }
        Pump();
    }

    /// <summary>Writes one byte that GRBL carries out at once.</summary>
    /// <returns>False if it was not written: no connection, or not allowed for this controller.</returns>
    public bool SendRealtime(RealtimeCommand command)
    {
        if (!Enum.IsDefined(command)) throw new ArgumentOutOfRangeException(nameof(command));
        bool written;
        lock (mWriteLock)
        {
            lock (mLock)
            {
                if (!mStarted || mClosed) return false;
                if (command is RealtimeCommand.Resume or RealtimeCommand.StatusQuery && mState.Compatibility != ControllerCompatibility.Supported)
                    return false;
                if (command == RealtimeCommand.Reset)
                {
                    mAwaitingGreeting = true;
                    if (mStage != Stage.None) WaitForGreeting();
                    EndWaiting(CommandFailure.ControllerRestarted);
                }
            }
            written = WriteRealtime(command);
        }
        Flush();
        return written;
    }

    //Needs mWriteLock
    private bool WriteRealtime(RealtimeCommand command)
    {
        lock (mLock)
        {
            if (mClosed) return false;
            byte value = (byte)command;
            Log(TrafficDirection.Realtime, value is > 0x20 and < 0x7F ? ((char)value).ToString() : string.Create(CultureInfo.InvariantCulture, $"0x{value:X2}"));
        }
        return Write([(byte)command]);
    }

    /// <summary>Reserves the connection for a job. Null if something is unanswered or the controller is not ready for a job.</summary>
    public JobLease? TryBeginJob()
    {
        lock (mLock)
        {
            if (mWaiting.Count > 0 || mSent.Count > 0 || Refusal(new LineKind { Moves = true }) != null) return null;
            return mJob = new JobLease(this);
        }
    }

    internal bool TrySend(JobLease job, string line, Action<CommandResult> answered)
    {
        if (GrblLine.Problem(line, mState.ReceiveBuffer) is { } problem) throw new ArgumentException(problem, nameof(line));
        var command = new Command(line, GrblLine.Kind(line), Timeout.InfiniteTimeSpan) { Answered = answered };
        lock (mWriteLock)
        {
            lock (mLock)
            {
                if (mJob != job || mClosed || mAwaitingGreeting || mState.Phase != ConnectionPhase.Ready || mWaiting.Count > 0 || !HasRoom(command)) return false;
                Register(command);
            }
            Write(Encoding.ASCII.GetBytes(line + "\n"));
        }
        Flush();
        return true;
    }

    internal void MarkPositionDoubtful()
    {
        lock (mLock) Change(mState with { PositionDoubtful = true });
        Flush();
    }

    internal void EndJob(JobLease job)
    {
        lock (mLock)
            if (mJob == job) mJob = null;
    }

    /// <summary>Sends what can be sent, then raises the events. Must be called without a lock.</summary>
    private void Pump()
    {
        bool nothing;
        lock (mLock) nothing = mWaiting.Count == 0;
        if (nothing)
        {
            Flush();
            return;
        }
        lock (mWriteLock)
        {
            while (true)
            {
                Command? command;
                lock (mLock) command = TakeNext();
                if (command == null || !Write(Encoding.ASCII.GetBytes(command.Text + "\n"))) break;
            }
        }
        Flush();
    }

    private Command? TakeNext()
    {
        if (mClosed || mAwaitingGreeting || mState.CommandOverdue || mWaiting.First is not { } first) return null;
        Command command = first.Value;
        if (!HasRoom(command))
        {
            if (mSent.Count > 0) return null;
            //The controller has reported a smaller buffer since the line was accepted. It would block all others
            mWaiting.RemoveFirst();
            Finish(command, CommandOutcome.NotSent, CommandFailure.NotAllowed);
            return TakeNext();
        }

        mWaiting.RemoveFirst();
        Register(command);
        return command;
    }

    private bool HasRoom(Command command)
    { return mSent.Last?.Value.Kind.Alone != true && mUnanswered + command.Length <= mState.ReceiveBuffer - 1; }

    private void Register(Command command)
    {
        mSent.AddLast(command);
        mUnanswered += command.Length;
        if (command.Timeout != Timeout.InfiniteTimeSpan)
            command.Timer = mTime.CreateTimer(_ => OnTimeout(command), null, command.Timeout, Timeout.InfiniteTimeSpan);
        Log(TrafficDirection.Sent, command.Text);
    }

    //Needs mWriteLock
    [SuppressMessage("Design", "CA1031", Justification = "Streams throw many types. Each of them means that the connection is lost.")]
    private bool Write(byte[] bytes)
    {
        try
        {
            mStream.Write(bytes);
            mStream.Flush();
            return true;
        }
        catch (Exception e)
        {
            Close("The connection was lost: " + e.Message);
            return false;
        }
    }

    //---------- Receiving ----------

    [SuppressMessage("Design", "CA1031", Justification = "Streams throw many types. Each of them means that the connection is lost.")]
    private void ReadAll()
    {
        var buffer = new byte[1024];
        var line = new StringBuilder();
        while (true)
        {
            int count;
            string reason = "the controller is no longer there.";
            try { count = mStream.Read(buffer, 0, buffer.Length); }
            catch (Exception e) { count = 0; reason = e.Message; }
            if (count <= 0)
            {
                Close("The connection was lost: " + reason);
                Flush();
                return;
            }
            foreach (byte b in buffer.AsSpan(0, count))
            {
                if (b == '\r') continue;
                if (b != '\n') line.Append((char)b);
                if (b != '\n' && line.Length < MaxReceivedLine) continue;
                OnLine(line.ToString());
                line.Clear();
            }
        }
    }

    private void OnLine(string text)
    {
        GrblResponse response = GrblResponseParser.Parse(text);
        if (response is GrblResponse.Empty) return;
        lock (mLock)
        {
            if (mClosed) return;
            bool answer = response is GrblResponse.Ok or GrblResponse.Error;
            bool unexpected = answer ? mSent.Count == 0 : response is GrblResponse.Greeting && mStage != Stage.WaitForGreeting && !mAwaitingGreeting;
            Log(TrafficDirection.Received, text,
                unexpected ? TrafficNote.Unexpected : answer && mSent.First!.Value.Finished ? TrafficNote.Late : TrafficNote.None);

            mLastLine = mTime.GetTimestamp();
            if (mStage == Stage.WaitForGreeting && response is not GrblResponse.Greeting && mUnknownText.Length < MaxUnknownGreeting)
            {
                mUnknownText = (mUnknownText + " " + text).Trim();
                if (mUnknownText.Length > MaxUnknownGreeting) mUnknownText = mUnknownText[..MaxUnknownGreeting];
            }

            switch (response)
            {
                case GrblResponse.Ok or GrblResponse.Error: OnAnswer(response); break;
                case GrblResponse.Greeting greeting: OnGreeting(greeting); break;
                case GrblResponse.Status: OnStatus(response); break;
                case GrblResponse.Alarm:
                    Change(mState.Apply(response));
                    EndWaiting(CommandFailure.Alarm);
                    break;
                //The end of check mode restarts GRBL after the ok
                case GrblResponse.Message { Text: "Disabled" } when mSent.First?.Value is { Kind.CheckMode: true } check: check.Restarts = true; break;
                default: Change(mState.Apply(response)); break;
            }
        }
        Pump();
    }

    private void OnAnswer(GrblResponse response)
    {
        if (mSent.First is not { } first) return;
        Command command = first.Value;
        mSent.RemoveFirst();
        mUnanswered -= command.Length;
        command.Timer?.Dispose();
        if (response is GrblResponse.Ok)
        {
            if (command.Kind.Setting is { } setting) Change(mState.Apply(setting));
            if (command.Kind.System is { } system) Change(mState with { CoordinateSystem = system });
            //A job does not know where the machine really is. Only the user can end the doubt
            if (command.Answered == null && command.Kind.ChangesOrigin) Change(mState with { OriginChanges = mState.OriginChanges + 1 });
            if (command.Kind.Homing || (command.Answered == null && command.Kind.SetsOriginHere)) Change(mState with { PositionDoubtful = false });
            if (command.Restarts) mAwaitingGreeting = true;
            if (command.Kind.Restores) mReadAgainAfterGreeting = true;
        }
        if (command.Kind.Homing || command.Kind.Alone) mLastStatus = mTime.GetTimestamp();
        if (command.Overdue) Change(mState with { CommandOverdue = mSent.Any(c => c.Overdue) });
        Finish(command, new CommandResult(CommandOutcome.Answered, response, null));
    }

    private void OnGreeting(GrblResponse.Greeting greeting)
    {
        bool sameController = mStage == Stage.None && mAwaitingGreeting && !mReadAgainAfterGreeting && greeting.Text == mState.Greeting;
        mAwaitingGreeting = mReadAgainAfterGreeting = false;
        mStageNumber++;
        Change(mState.Apply(greeting) with { CommandOverdue = false });
        EndWaiting(CommandFailure.ControllerRestarted);
        EndSent(CommandFailure.ControllerRestarted);
        mLastStatus = mTime.GetTimestamp();

        if (sameController)
            Change(mState with { Phase = ConnectionPhase.Ready });
        else
        {
            //Perhaps another controller, or the same one with other settings
            Change(mState with { Settings = GrblSettings.Empty });
            Settle();
        }
    }

    private void OnStatus(GrblResponse response)
    {
        mLastStatus = mTime.GetTimestamp();
        ControllerState state = mState.Apply(response) with { LastStatus = mTime.GetUtcNow() };
        if (state.Phase == ConnectionPhase.NotResponding) state = state with { Phase = ConnectionPhase.Ready };
        Change(state);

        //GRBL refuses these queries while it moves, so they may have failed while connecting. They are repeated only once
        if (mMissing.Count > 0 && state.Machine == MachineState.Idle && Refusal(default) == null)
        {
            string[] missing = [.. mMissing];
            mMissing.Clear();
            foreach (string line in missing) AddOwn(line, _ => { });
        }
    }

    private void OnStatusTimer()
    {
        lock (mLock)
        {
            if (mClosed || mState.Compatibility != ControllerCompatibility.Supported
                || mState.Phase is not (ConnectionPhase.Ready or ConnectionPhase.NotResponding)) return;
            //GRBL gives no status while it homes or writes to its memory, and after a limit alarm until it is reset
            if (mState.AlarmCode is 1 or 2 || mSent.Any(c => c.Kind.Homing || c.Kind.Alone))
                mLastStatus = mTime.GetTimestamp();
            else if (mState.Phase == ConnectionPhase.Ready && mTime.GetElapsedTime(mLastStatus) >= StatusTimeout)
            {
                Change(mState with { Phase = ConnectionPhase.NotResponding });
                //They must not start by surprise when the controller answers again
                EndWaiting(CommandFailure.NotAllowed);
            }
        }
        //If someone is writing, this query is left out instead of waiting
        if (Monitor.TryEnter(mWriteLock))
        {
            try { WriteRealtime(RealtimeCommand.StatusQuery); }
            finally { Monitor.Exit(mWriteLock); }
        }
        Flush();
    }

    //---------- Ending ----------

    /// <summary>Closes the connection. It sends nothing and does not stop the machine, which finishes what it has received.</summary>
    public void Dispose()
    {
        lock (mLock)
        {
            if (mDisposed) return;
            mDisposed = true;
            Close(null);
        }
        mStream.Dispose();
        Flush();
    }

    /// <param name="failure">Null if the user closes the connection.</param>
    private void Close(string? failure)
    {
        lock (mLock)
        {
            if (mClosed && failure != null) return;
            mClosed = true;
            mStage = Stage.None;
            mStageTimer?.Dispose();
            mStatusTimer?.Dispose();
            Change(mState with { Phase = failure == null ? ConnectionPhase.Disconnected : ConnectionPhase.Failed, Failure = failure ?? mState.Failure, CommandOverdue = false });
            EndWaiting(CommandFailure.Disconnected);
            EndSent(CommandFailure.Disconnected);
            FinishConnecting(c => { if (failure == null) c.TrySetCanceled(); else c.TrySetException(new IOException(failure)); });
        }
        if (failure != null) mStream.Dispose();
    }

    private void EndWaiting(CommandFailure reason)
    {
        Command[] commands = [.. mWaiting];
        mWaiting.Clear();
        foreach (Command command in commands) Finish(command, CommandOutcome.NotSent, reason);
    }

    private void EndSent(CommandFailure reason)
    {
        Command[] commands = [.. mSent];
        mSent.Clear();
        mUnanswered = 0;
        foreach (Command command in commands)
        {
            command.Timer?.Dispose();
            Finish(command, CommandOutcome.NoAnswer, reason);
        }
    }

    private void Finish(Command command, CommandOutcome outcome, CommandFailure reason)
    { Finish(command, new CommandResult(outcome, null, reason)); }

    /// <summary>Ends the waiting of the caller. The first call wins.</summary>
    private void Finish(Command command, CommandResult result)
    {
        if (command.Finished) return;
        command.Finished = true;
        command.Cancellation.Unregister();      //Dispose would wait for a callback that may be waiting for our lock
        if (command.Answered is { } answered) mEvents.Enqueue(() => answered(result));
        else mCompletions.Enqueue(() => command.Completion.SetResult(result));
        command.Done?.Invoke(result);
    }

    //---------- Events ----------

    private void Change(ControllerState state)
    {
        if (state == mState) return;
        mState = state;
        mEvents.Enqueue(() => StateChanged?.Invoke(state));
    }

    private void Log(TrafficDirection direction, string text, TrafficNote note = TrafficNote.None)
    {
        var line = new TrafficLine(mTime.GetUtcNow(), direction, text, note);
        mEvents.Enqueue(() => Traffic?.Invoke(line));
    }

    /// <summary>
    /// Completes tasks and raises events, outside the lock. Only one thread raises events at a time, so their order is right. An event
    /// of another thread, or one caused by an event handler, is raised by the thread that is already doing it.
    /// </summary>
    private void Flush()
    {
        while (true)
        {
            Action? action;
            bool isEvent = false;
            lock (mLock)
            {
                if (!mCompletions.TryDequeue(out action))
                {
                    if (mRaising || !mEvents.TryDequeue(out action)) return;
                    mRaising = isEvent = true;
                }
            }
            try { action(); }
            finally { if (isEvent) lock (mLock) mRaising = false; }
        }
    }
}
