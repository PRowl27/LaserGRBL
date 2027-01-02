using Core.GCode;

namespace Protocol;

public enum MachineAction
{
    Jog, JogTo, GoToOrigin, SetOrigin, Frame, LaserFrame, Home, Unlock, TurnOnLaserMode,
    StopJogging, Pause, Resume, Stop, Reset
}

/// <summary>
/// Everything that the user can do with the machine besides the console, with the one condition for each action. Nothing here asks the
/// user: the questions before unlocking, laser mode and the laser frame are the task of the caller. Every member can be called from any thread.
/// </summary>
/// <remarks>The methods return null if the controller accepted the action, and otherwise a message for the user.</remarks>
public sealed class MachineActions
{
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HomingLimit = TimeSpan.FromSeconds(120);
    /// <summary>One that is going on, and two that wait.</summary>
    private const int MaxMoves = 3;
    /// <summary>The machine has left a line if it is farther away than this, in mm. Steps and statuses are not exact.</summary>
    private const decimal OnLine = 0.05m;
    private const decimal LaserFramePercent = 3;
    private const string NotFinished = "Another movement is not finished.";

    /// <summary>A jog that GRBL may not have finished. From and To are machine positions, and null if they are not known.</summary>
    private sealed class Move(Vector3m? from, Vector3m? to)
    {
        public readonly Vector3m? From = from, To = to;
        /// <summary>The number of statuses when GRBL accepted it. A later Idle means that it is finished.</summary>
        public int? Accepted;
    }

    private readonly GrblConnection mConnection;
    private readonly JobRunner mRunner;
    private readonly object mLock = new();
    private readonly List<Move> mMoves = [];
    private bool mBusy, mHoming;            //an action that no other may interrupt
    private int mStops;

    public MachineActions(GrblConnection connection, JobRunner runner)
    {
        mConnection = connection;
        mRunner = runner;
        connection.StateChanged += OnState;
    }

    //---------- Conditions ----------

    /// <summary>Why the action is not possible now, or null if it is.</summary>
    /// <param name="file">The open file. Only the frames need it.</param>
    public string? WhyNot(MachineAction action, GrblFile? file = null)
    {
        if (Problem(action, mConnection.State, mRunner.Progress, file) is { } problem) return problem;
        if (action is MachineAction.StopJogging or MachineAction.Pause or MachineAction.Resume or MachineAction.Stop or MachineAction.Reset) return null;
        lock (mLock)
        {
            if (mBusy) return NotFinished;
            if (action is MachineAction.Jog or MachineAction.JogTo) return mMoves.Count < MaxMoves ? null : "Two movements are already waiting.";
            return mMoves.Count == 0 ? null : NotFinished;      //the last status can be older than the last jog
        }
    }

    /// <summary>The conditions, without what is only known from the actions before.</summary>
    internal static string? Problem(MachineAction action, ControllerState state, JobProgress job, GrblFile? file = null)
    {
        if (state.Phase is ConnectionPhase.Disconnected or ConnectionPhase.Failed) return "No controller is connected.";
        switch (action)
        {
            case MachineAction.StopJogging or MachineAction.Stop or MachineAction.Reset: return null;
            case MachineAction.Pause: return job.Phase is JobPhase.Running or JobPhase.Finishing or JobPhase.Resuming ? null : "No job is running.";
            case MachineAction.Resume: return job.Phase == JobPhase.Paused ? null : "No job is paused.";
        }

        if (state.Phase != ConnectionPhase.Ready) return state.Phase == ConnectionPhase.NotResponding ? "The controller does not answer." : "The controller is not ready yet.";
        if (state.Compatibility != ControllerCompatibility.Supported) return state.CompatibilityReason;
        if (state.CommandOverdue) return "The controller has not answered the last command.";
        if (state.Settings.ReportsInches == null) return "The unit of the position is not known. Connect again.";
        if (job.IsActive) return "A job is not finished.";

        bool idle = state.Machine == MachineState.Idle, alarm = state.Machine == MachineState.Alarm;
        switch (action)
        {
            case MachineAction.Home when state.Settings.HomingEnabled != true: return "The machine has no homing ($22).";
            //GRBL reads nothing after these two until it is reset
            case MachineAction.Home or MachineAction.Unlock when alarm && state.AlarmCode is 1 or 2: return "Reset the controller first.";
            case MachineAction.Unlock: return alarm ? null : "The machine is not locked.";
            case MachineAction.Home when alarm: return null;
            case MachineAction.Jog or MachineAction.JogTo when state.Machine == MachineState.Jog: return null;
        }
        if (!idle) return state.Machine == MachineState.Unknown ? "The state of the machine is not known yet." : $"The machine is not idle. Its state is {state.Machine}.";

        switch (action)
        {
            case MachineAction.TurnOnLaserMode when state.Settings.LaserMode != false:
                return state.Settings.LaserMode == true ? "Laser mode is already on." : "The setting of the laser mode ($32) is not known. Connect again.";
            case MachineAction.Frame or MachineAction.LaserFrame:
                if (file == null) return "No file is open.";
                if (file.PositionIsUncertain) return "The file uses positions that only the controller knows, so its frame is not known.";
                if (FrameOf(file) is not { } frame) return "The file has no movement.";
                if (action == MachineAction.LaserFrame)
                    return LaserFrame(frame, state.Settings) is { } program
                        ? JobCheck.Check(program, state).FirstOrDefault(i => i.Blocks)?.Message
                        : "The power range of the controller is not known or wrong ($30, $31).";
                break;
        }
        return null;
    }

    //---------- Frame ----------

    private readonly record struct Rectangle(decimal Left, decimal Bottom, decimal Right, decimal Top);

    /// <summary>What the file draws, or where it moves if it draws nothing. Null if it stays in one place.</summary>
    private static Rectangle? FrameOf(GrblFile file)
    {
        ProgramRange.XYRange range = file.Range.DrawingRange.ValidRange ? file.Range.DrawingRange : file.Range.MovingRange;
        return range.ValidRange && (range.X.Min < range.X.Max || range.Y.Min < range.Y.Max) ? new Rectangle(range.X.Min, range.Y.Min, range.X.Max, range.Y.Max) : null;
    }

    /// <summary>A warning to show before framing, or null.</summary>
    public string? FrameWarning(GrblFile file)
    {
        GrblSettings settings = mConnection.State.Settings;
        return FrameOf(file) is { } frame && (frame.Right - frame.Left > settings.TravelX || frame.Top - frame.Bottom > settings.TravelY)
            ? FormattableString.Invariant($"The frame is larger than the machine: {frame.Right - frame.Left:0.#} × {frame.Top - frame.Bottom:0.#} mm on {settings.TravelX:0.#} × {settings.TravelY:0.#} mm.")
            : null;
    }

    private static GrblFile? LaserFrame(Rectangle frame, GrblSettings settings)
    {
        if (settings.MaxPower is not { } max || settings.MinPower is not { } min || new PowerScale(max, min) is not { IsValid: true } scale) return null;
        decimal power = scale.PowerFor(LaserFramePercent);
        //With a small $30, 1 would be much more than 3%
        if (power >= 1) power = Math.Floor(power);
        string[] lines =
        [
            FormattableString.Invariant($"G0X{frame.Left:0.###}Y{frame.Bottom:0.###}"),
            FormattableString.Invariant($"M4S{power:0.###}"),
            FormattableString.Invariant($"G1Y{frame.Top:0.###}F1000"),
            FormattableString.Invariant($"G1X{frame.Right:0.###}"),
            FormattableString.Invariant($"G1Y{frame.Bottom:0.###}"),
            FormattableString.Invariant($"G1X{frame.Left:0.###}"),
            "M5"
        ];
        var program = new GrblFile();
        program.Load(new StringReader(string.Join('\n', lines)), false);
        return program;
    }

    //---------- Moving ----------

    /// <summary>Moves by a distance in mm. The speed is in mm/min, and is limited to what the machine can do.</summary>
    public async Task<string?> Jog(decimal x, decimal y, decimal speed)
    {
        if (x == 0 && y == 0) throw new ArgumentException("There is no distance.");
        string line = FormattableString.Invariant($"$J=G91G21{(x == 0 ? "" : FormattableString.Invariant($"X{x:0.###}"))}{(y == 0 ? "" : FormattableString.Invariant($"Y{y:0.###}"))}F{Limited(speed, x != 0, y != 0):0.###}");
        if (WhyNot(MachineAction.Jog) is { } problem) return problem;
        ControllerState state = mConnection.State;
        Move move;
        int stops;
        lock (mLock)
        {
            if (mBusy || mMoves.Count >= MaxMoves) return NotFinished;      //another thread was faster
            //If something else moves the machine, nobody knows where this one begins
            Vector3m? from = mMoves.Count > 0 ? mMoves[^1].To : state.Machine == MachineState.Idle ? state.MachinePosition : null;
            move = new Move(from, from + new Vector3m(x, y, 0));
            mMoves.Add(move);
            stops = mStops;
        }
        return await SendMove(line, move, stops);
    }

    /// <summary>Moves to a work position in mm.</summary>
    public async Task<string?> JogTo(decimal x, decimal y, decimal speed)
    {
        if (WhyNot(MachineAction.JogTo) is { } problem) return problem;
        Move move;
        int stops;
        lock (mLock)
        {
            if (mBusy || mMoves.Count >= MaxMoves) return NotFinished;
            mMoves.Add(move = new Move(null, null));
            stops = mStops;
        }
        return await SendMove(To(x, y, speed), move, stops);
    }

    public Task<string?> GoToOrigin(decimal speed) => Alone(MachineAction.GoToOrigin, null, stops => SendMoves([To(0, 0, speed)], stops));

    /// <summary>Moves around the file with the laser off.</summary>
    public Task<string?> Frame(GrblFile file, decimal speed)
    {
        return Alone(MachineAction.Frame, file, async stops =>
        {
            Rectangle f = FrameOf(file)!.Value;
            return await Send("M5S0", AnswerLimit) ?? await SendMoves(
                [To(f.Left, f.Bottom, speed), To(f.Left, f.Top, speed), To(f.Right, f.Top, speed), To(f.Right, f.Bottom, speed), To(f.Left, f.Bottom, speed)], stops);
        });
    }

    /// <summary>Burns nothing, but the laser is on at 3%. It is a job: see the progress of the runner.</summary>
    public string? StartLaserFrame(GrblFile file)
    {
        if (WhyNot(MachineAction.LaserFrame, file) is { } problem) return problem;
        return FrameOf(file) is { } frame && LaserFrame(frame, mConnection.State.Settings) is { } program
            ? StartJob(program).FirstOrDefault()?.Message
            : "The power range of the controller is not known or wrong ($30, $31).";
    }

    /// <summary>Starts a job, if no movement is going on. Everything else is as in <see cref="JobRunner.Start"/>.</summary>
    public IReadOnlyList<JobIssue> StartJob(GrblFile file)
    {
        lock (mLock)
            if (mBusy || mMoves.Count > 0) return [new JobIssue(true, NotFinished)];
        return mRunner.Start(file);
    }

    private string To(decimal x, decimal y, decimal speed)
    { return FormattableString.Invariant($"$J=G90G21X{x:0.###}Y{y:0.###}F{Limited(speed, true, true):0.###}"); }

    private decimal Limited(decimal speed, bool x, bool y)
    {
        if (speed <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
        GrblSettings settings = mConnection.State.Settings;
        if (x && settings.MaxRateX is > 0 and { } maxX) speed = Math.Min(speed, maxX);
        if (y && settings.MaxRateY is > 0 and { } maxY) speed = Math.Min(speed, maxY);
        return speed;
    }

    //One after another, so that nothing is left to be sent after a stop
    private async Task<string?> SendMoves(string[] lines, int stops)
    {
        foreach (string line in lines)
        {
            var move = new Move(null, null);
            lock (mLock)
            {
                if (stops != mStops) return null;
                mMoves.Add(move);
            }
            if (await SendMove(line, move, stops) is { } problem) return problem;
        }
        return null;
    }

    private async Task<string?> SendMove(string line, Move move, int stops)
    {
        string? problem = await Send(line, AnswerLimit);
        bool stopped;
        lock (mLock)
        {
            if (problem == null) move.Accepted = mConnection.State.StatusCount;
            else mMoves.Remove(move);
            stopped = stops != mStops;
        }
        //GRBL ignores the stop of a jog that it has received but not begun
        if (stopped) mConnection.SendRealtime(RealtimeCommand.CancelJog);
        return problem;
    }

    //---------- Other actions ----------

    /// <summary>The place where the machine stands becomes X0 Y0 Z0, as in the original.</summary>
    public Task<string?> SetOrigin() => Alone(MachineAction.SetOrigin, null, _ => Send("G92 X0 Y0 Z0", AnswerLimit));

    public Task<string?> Unlock() => Alone(MachineAction.Unlock, null, _ => Send("$X", AnswerLimit));

    public Task<string?> TurnOnLaserMode() => Alone(MachineAction.TurnOnLaserMode, null, _ => Send("$32=1", AnswerLimit));

    public Task<string?> Home()
    {
        return Alone(MachineAction.Home, null, async _ =>
        {
            lock (mLock) mHoming = true;
            try { return await Send("$H", HomingLimit); }
            finally { lock (mLock) mHoming = false; }
        });
    }

    /// <summary>Ends all jogs, also those that wait.</summary>
    public void StopJogging()
    {
        lock (mLock) mStops++;
        mConnection.SendRealtime(RealtimeCommand.CancelJog);
    }

    public void Pause() => mRunner.Pause();
    public void Resume() => mRunner.Resume();
    public void Reset() => mRunner.Reset();

    /// <summary>Stops whatever goes on: a job, a jog, homing, or a movement from the console.</summary>
    public void Stop()
    {
        bool job = mRunner.Progress.IsActive;
        mRunner.Stop();
        if (job) return;
        StopJogging();
        bool homing;
        lock (mLock) homing = mHoming;
        //Nothing but a reset ends these for good
        if (homing || mConnection.State.Machine is MachineState.Run or MachineState.Hold or MachineState.Door or MachineState.Home) mRunner.Reset();
    }

    private async Task<string?> Alone(MachineAction action, GrblFile? file, Func<int, Task<string?>> send)
    {
        if (WhyNot(action, file) is { } problem) return problem;
        int stops;
        lock (mLock)
        {
            if (mBusy || mMoves.Count > 0) return NotFinished;
            mBusy = true;
            stops = mStops;
        }
        try { return await send(stops); }
        finally { lock (mLock) mBusy = false; }
    }

    private async Task<string?> Send(string line, TimeSpan limit)
    {
        CommandResult result = await mConnection.SendAsync(line, limit).ConfigureAwait(false);
        return result switch
        {
            { Response: GrblResponse.Ok } => null,
            { Response: GrblResponse.Error { Code: 0 } error } => $"The controller refused {line}: {error.Text}",
            { Response: GrblResponse.Error error } => $"The controller refused {line}: {GrblTexts.Error(error.Code)}",
            { Outcome: CommandOutcome.NoAnswer, Failure: CommandFailure.TimedOut } => $"The controller has not answered {line}. It may still carry it out.",
            { Failure: CommandFailure.ControllerRestarted } => $"The controller was reset before it answered {line}.",
            { Failure: CommandFailure.Disconnected } => "The connection was closed.",
            { Failure: CommandFailure.Alarm } => $"{line} was not sent because of an alarm.",
            { Failure: CommandFailure.CommandOverdue } => "The controller has not answered the last command.",
            { Failure: CommandFailure.JobActive } => "A job is not finished.",
            _ => $"{line} was not sent."
        };
    }

    //---------- State ----------

    private void OnState(ControllerState state)
    {
        lock (mLock)
        {
            if (state.Machine == MachineState.Alarm) mMoves.Clear();        //it has ended them
            else if (state.Machine == MachineState.Idle) mMoves.RemoveAll(m => state.StatusCount > m.Accepted);
            else
                while (mMoves.Count > 1 && mMoves[0] is { Accepted: not null, From: { } from, To: { } to } && state.MachinePosition is { } at && !IsOn(from, to, at))
                    mMoves.RemoveAt(0);
        }
    }

    private static bool IsOn(Vector3m from, Vector3m to, Vector3m at)
    {
        decimal dx = to.X - from.X, dy = to.Y - from.Y, px = at.X - from.X, py = at.Y - from.Y;
        decimal length = dx * dx + dy * dy;
        decimal part = length == 0 ? 0 : Math.Clamp((px * dx + py * dy) / length, 0, 1);
        decimal x = px - part * dx, y = py - part * dy;
        return x * x + y * y <= OnLine * OnLine;
    }
}
