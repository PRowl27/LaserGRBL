using Core.GCode;

namespace Protocol.Tests;

public class MachineActionsTests
{
    private static readonly JobProgress Running = JobProgress.None with { Phase = JobPhase.Running };

    private static ControllerState Ready(MachineState machine) => ControllerState.Initial
        .Apply(GrblResponseParser.Parse(ScriptedController.Grbl11))
        .Apply(new GrblResponse.Setting(13, "0")).Apply(new GrblResponse.Setting(22, "1"))
        .Apply(new GrblResponse.Setting(30, "1000")).Apply(new GrblResponse.Setting(31, "0")).Apply(new GrblResponse.Setting(32, "1"))
        with { Phase = ConnectionPhase.Ready, Machine = machine };

    private static GrblFile Square => JobRig.File("M4 S100", "G0 X10 Y5", "G1 X30 F1000", "G1 Y25", "G1 X10", "G1 Y5", "M5");

    private static bool Allowed(MachineAction action, ControllerState state, JobProgress job) => MachineActions.Problem(action, state, job, Square) == null;

    //---------- Conditions: one row for each action ----------

    public static TheoryData<MachineAction, MachineState[]> WithoutAJob => new()
    {
        { MachineAction.Jog, [MachineState.Idle, MachineState.Jog] },
        { MachineAction.JogTo, [MachineState.Idle, MachineState.Jog] },
        { MachineAction.GoToOrigin, [MachineState.Idle] },
        { MachineAction.SetOrigin, [MachineState.Idle] },
        { MachineAction.Frame, [MachineState.Idle] },
        { MachineAction.LaserFrame, [MachineState.Idle] },
        { MachineAction.Home, [MachineState.Idle, MachineState.Alarm] },
        { MachineAction.Unlock, [MachineState.Alarm] },
        { MachineAction.TurnOnLaserMode, [MachineState.Idle] },
        { MachineAction.StopJogging, Enum.GetValues<MachineState>() },
        { MachineAction.Pause, [] },
        { MachineAction.Resume, [] },
        { MachineAction.Stop, Enum.GetValues<MachineState>() },
        { MachineAction.Reset, Enum.GetValues<MachineState>() },
    };

    [Theory, MemberData(nameof(WithoutAJob))]
    public void EveryActionInEveryState(MachineAction action, MachineState[] allowed)
    {
        foreach (MachineState machine in Enum.GetValues<MachineState>())
        {
            ControllerState state = Ready(machine);
            if (action == MachineAction.TurnOnLaserMode) state = state.Apply(new GrblResponse.Setting(32, "0")) with { Machine = machine };
            Assert.True(allowed.Contains(machine) == Allowed(action, state, JobProgress.None), $"{action} in {machine}");

            bool always = action is MachineAction.StopJogging or MachineAction.Stop or MachineAction.Reset;
            Assert.True((always || action == MachineAction.Pause) == Allowed(action, state, Running), $"{action} in {machine} during a job");
            Assert.Equal(always || action == MachineAction.Resume, Allowed(action, state, Running with { Phase = JobPhase.Paused }));

            foreach (ControllerState bad in new[]
                     {
                         state with { Phase = ConnectionPhase.NotResponding }, state with { Phase = ConnectionPhase.Connecting }, state with { CommandOverdue = true },
                         state with { Compatibility = ControllerCompatibility.Unknown, CompatibilityReason = "?" }, state with { Settings = GrblSettings.Empty }
                     })
                Assert.True(always == Allowed(action, bad, JobProgress.None), $"{action} in {bad}");
            Assert.False(Allowed(action, state with { Phase = ConnectionPhase.Disconnected }, Running));
            Assert.False(Allowed(action, state with { Phase = ConnectionPhase.Failed }, Running));
        }
    }

    [Fact]
    public void OtherConditions()
    {
        ControllerState idle = Ready(MachineState.Idle), alarm = Ready(MachineState.Alarm);
        string? Why(MachineAction action, ControllerState state, GrblFile? file = null) => MachineActions.Problem(action, state, JobProgress.None, file);

        Assert.Equal("The machine has no homing ($22).", Why(MachineAction.Home, idle.Apply(new GrblResponse.Setting(22, "0"))));
        foreach (int code in new[] { 1, 2 })
        {
            Assert.Equal("Reset the controller first.", Why(MachineAction.Home, alarm with { AlarmCode = code }));
            Assert.Equal("Reset the controller first.", Why(MachineAction.Unlock, alarm with { AlarmCode = code }));
        }
        Assert.Null(Why(MachineAction.Unlock, alarm with { AlarmCode = 9 }));
        Assert.Equal("Laser mode is already on.", Why(MachineAction.TurnOnLaserMode, idle));
        Assert.Equal("The machine is not idle. Its state is Run.", Why(MachineAction.Jog, Ready(MachineState.Run)));

        foreach (MachineAction frame in new[] { MachineAction.Frame, MachineAction.LaserFrame })
        {
            Assert.Equal("No file is open.", Why(frame, idle));
            Assert.Equal("The file has no movement.", Why(frame, idle, JobRig.File("M5")));
            Assert.Contains("only the controller knows", Why(frame, idle, JobRig.File("G28", "G1 X10 F100")));
        }
        Assert.Null(Why(MachineAction.Frame, idle.Apply(new GrblResponse.Setting(32, "0")), Square));
        Assert.Contains("Laser mode is off", Why(MachineAction.LaserFrame, idle.Apply(new GrblResponse.Setting(32, "0")), Square));
        Assert.Contains("$30, $31", Why(MachineAction.LaserFrame, idle.Apply(new GrblResponse.Setting(31, "1000")), Square));
    }

    //---------- What is sent ----------

    private static async Task<(JobRig Job, MachineActions Actions)> Create(Action<JobRig>? prepare = null, params string[] settings)
    {
        JobRig job = await JobRig.Create(prepare);
        foreach (string setting in settings) await job.Rig.Send(setting).IsOk();
        job.Rig.Controller.Lines.Clear();
        return (job, new MachineActions(job.Rig.Connection, job.Runner));
    }

    private static async Task Done(Task<string?> action) => Assert.Null(await action.WaitAsync(TimeSpan.FromSeconds(20)));

    [Fact]
    public async Task ExactLines()
    {
        (JobRig job, MachineActions actions) = await Create(null, "$110=5000", "$111=800", "$22=1", "$32=0");
        using JobRig _ = job;
        async Task Sends(Task<string?> action, params string[] lines)
        {
            await Done(action);
            Assert.Equal(lines, job.Rig.Controller.Lines);
            job.Rig.Controller.Lines.Clear();
            job.Advance(0.5);
        }

        await Sends(actions.Jog(10, 0, 1000), "$J=G91G21X10F1000");
        await Sends(actions.Jog(-0.1m, 0, 6000), "$J=G91G21X-0.1F5000");
        await Sends(actions.Jog(0, 5, 1000), "$J=G91G21Y5F800");
        await Sends(actions.Jog(-50, 50, 1000), "$J=G91G21X-50Y50F800");
        await job.Rig.Send("$111=9000").IsOk();
        job.Rig.Controller.Lines.Clear();
        await Sends(actions.Jog(0, 5, 6000), "$J=G91G21Y5F6000");
        await job.Rig.Send("$111=800").IsOk();
        job.Rig.Controller.Lines.Clear();
        await Sends(actions.JogTo(12.3456m, -3, 500), "$J=G90G21X12.346Y-3F500");
        await Sends(actions.GoToOrigin(700), "$J=G90G21X0Y0F700");
        await Sends(actions.SetOrigin(), "G92 X0 Y0 Z0");
        await Sends(actions.Frame(Square, 1000), "M5S0", "$J=G90G21X10Y5F800", "$J=G90G21X10Y25F800", "$J=G90G21X30Y25F800", "$J=G90G21X30Y5F800", "$J=G90G21X10Y5F800");
        await Sends(actions.TurnOnLaserMode(), "$32=1");
        await Sends(actions.Home(), "$H");
        job.Set("Alarm");
        await Sends(actions.Unlock(), "$X");
        Assert.Equal(0, job.Rig.Controller.Count(RealtimeCommand.CancelJog));
        actions.StopJogging();
        Assert.Equal(1, job.Rig.Controller.Count(RealtimeCommand.CancelJog));
    }

    [Theory]
    [InlineData("1000", "0", "S30")]
    [InlineData("1000", "100", "S127")]
    [InlineData("255", "0", "S7")]
    [InlineData("1", "0", "S0.03")]     //S1 would be full power
    public async Task LaserFrame(string max, string min, string power)
    {
        (JobRig job, MachineActions actions) = await Create(null, "$30=" + max, "$31=" + min);
        using JobRig _ = job;
        var sample = new GrblFile();
        sample.LoadFile(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sailfish_point.nc"), false);
        Assert.Null(actions.StartLaserFrame(sample));
        job.Advance(1);
        Assert.Equal(["G0X-10.8Y-14.9", "M4" + power, "G1Y10.7F1000", "G1X10.8", "G1Y-14.9", "G1X-10.8", "M5"], job.Rig.Controller.Lines[4..11]);
        Assert.Equal(JobPhase.Completed, job.Phase);
    }

    [Fact]
    public async Task FrameLargerThanTheMachine()
    {
        (JobRig job, MachineActions actions) = await Create(null, "$130=15", "$131=400");
        using JobRig _ = job;
        Assert.Equal("The frame is larger than the machine: 20 × 20 mm on 15 × 400 mm.", actions.FrameWarning(Square));
        await job.Rig.Send("$130=20").IsOk();
        Assert.Null(actions.FrameWarning(Square));
    }

    //---------- Jogs that wait ----------

    private static Vector3m At(decimal x, decimal y = 0) => new(x, y, 0);

    [Fact]
    public async Task AtMostTwoJogsWait()
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        await Done(actions.Jog(10, 0, 1000));
        job.Set("Jog");
        await Done(actions.Jog(10, 0, 1000));
        await Done(actions.Jog(0, 10, 1000));
        Assert.Equal("Two movements are already waiting.", await actions.Jog(10, 0, 1000));
        Assert.Equal("The machine is not idle. Its state is Jog.", await actions.SetOrigin());

        job.Position = At(9.9m);
        job.Set("Jog");
        Assert.NotNull(actions.WhyNot(MachineAction.Jog));
        job.Position = At(10.1m);
        job.Set("Jog");
        Assert.Null(actions.WhyNot(MachineAction.Jog));
        job.Position = At(20, 0.1m);
        job.Set("Jog");
        await Done(actions.Jog(10, 0, 1000));
        await Done(actions.Jog(10, 0, 1000));
        Assert.NotNull(actions.WhyNot(MachineAction.Jog));
        Assert.Equal(5, job.Rig.Controller.Lines.Count);

        job.Set("Idle");
        Assert.Null(actions.WhyNot(MachineAction.Jog));
        Assert.Null(actions.WhyNot(MachineAction.SetOrigin));
    }

    [Fact]
    public async Task AnOldIdleStatusDoesNotCount()
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        await Done(actions.Jog(10, 0, 1000));
        job.Say("[GC:G0 G55 G17 G21 G90 G94 M5 M9 T0 F0 S0]");       //a change, but no status
        Assert.Equal(("G55", MachineState.Idle), (job.Rig.State.CoordinateSystem, job.Rig.State.Machine));
        foreach (MachineAction action in new[] { MachineAction.SetOrigin, MachineAction.GoToOrigin, MachineAction.Frame, MachineAction.Home })
            Assert.NotNull(actions.WhyNot(action, Square));
        Assert.Equal("Another movement is not finished.", await actions.SetOrigin());
        Assert.Equal("Another movement is not finished.", Assert.Single(actions.StartJob(Square)).Message);
        Assert.Single(job.Rig.Controller.Lines);
        job.Set("Idle");
        Assert.Empty(actions.StartJob(Square));
    }

    [Theory]
    [InlineData("error:15", "travel")]
    [InlineData("error:9", "")]
    public async Task ARefusedJogDoesNotWait(string answer, string reason)
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        job.Rig.Controller.Answer = line => line.StartsWith("$J") ? [answer] : ["ok"];
        for (int i = 0; i < 5; i++)
        {
            string? message = await actions.Jog(1000, 0, 1000);
            Assert.StartsWith("The controller refused $J=G91G21X1000F", message);
            Assert.Contains(reason, message, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Null(actions.WhyNot(MachineAction.SetOrigin));
    }

    [Theory]
    [InlineData("Alarm")]
    [InlineData("reset")]
    public async Task AnAlarmOrAResetEndsAllMovements(string what)
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        await Done(actions.Jog(10, 0, 1000));
        job.Set("Jog");
        if (what == "reset") actions.Reset();
        else
        {
            job.Set("Alarm");
            await Done(actions.Unlock());
        }
        job.Machine = "Idle";
        job.Advance(2);
        Assert.Null(actions.WhyNot(MachineAction.SetOrigin));
    }

    //---------- Stopping ----------

    [Fact]
    public async Task AfterAStopNothingMoreIsSent()
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        job.Rig.Controller.Answer = line => line.StartsWith("$J") ? null : ["ok"];
        Task<string?> frame = actions.Frame(Square, 1000);
        for (int i = 0; i < 2000 && job.Rig.Controller.Lines.Count < 2; i++) await Task.Delay(5);
        Assert.Equal("Another movement is not finished.", actions.WhyNot(MachineAction.Jog));
        actions.StopJogging();
        Assert.Equal(1, job.Rig.Controller.Count(RealtimeCommand.CancelJog));
        job.Say("ok");
        await Done(frame);
        //GRBL had ignored the first, because it had not begun the jog
        Assert.Equal(2, job.Rig.Controller.Count(RealtimeCommand.CancelJog));
        job.Advance(1);
        Assert.Equal(2, job.Rig.Controller.Lines.Count);
        Assert.Null(actions.WhyNot(MachineAction.Jog));
    }

    [Theory]
    [InlineData("Idle", 0)]
    [InlineData("Jog", 0)]
    [InlineData("Alarm", 0)]
    [InlineData("Run", 1)]
    [InlineData("Hold:0", 1)]
    [InlineData("Home", 1)]
    public async Task StopWithoutAJob(string machine, int resets)
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        job.Set(machine);
        int before = job.Resets;
        actions.Stop();
        job.Advance(1);
        Assert.Equal((1, resets), (job.Rig.Controller.Count(RealtimeCommand.CancelJog), job.Resets - before));
    }

    [Fact]
    public async Task StopWhileHoming()
    {
        (JobRig job, MachineActions actions) = await Create(null, "$22=1");
        using JobRig _ = job;
        job.Rig.Controller.Answer = line => line == "$H" ? null : ["ok"];
        job.Rig.Controller.Status = null;
        Task<string?> homing = actions.Home();
        job.Advance(100);               //longer than any other command
        Assert.False(homing.IsCompleted);
        int before = job.Resets;
        actions.Stop();
        Assert.Equal(before + 1, job.Resets);
        job.Advance(0.1);
        Assert.Equal("The controller was reset before it answered $H.", await homing.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task StopDuringAJob()
    {
        (JobRig job, MachineActions actions) = await Create();
        using JobRig _ = job;
        job.Answers = false;
        job.Machine = "Run";
        Assert.NotEmpty(job.Rig.Controller.Status!);
        job.Machine = "Idle";
        job.Start("G1 X10 F1000", "G1 X20");
        Assert.Equal("A job is not finished.", await actions.Jog(10, 0, 1000));
        job.Set("Run");
        actions.Stop();
        job.Advance(3);
        Assert.Equal((JobPhase.Stopped, 1, 0), (job.Phase, job.Holds, job.Rig.Controller.Count(RealtimeCommand.CancelJog)));
    }

    //---------- Simulated GRBL ----------

    [SimulatedFact]
    public async Task MovesTheSimulatedMachine()
    {
        using SimulatedJob job = await SimulatedJob.Open();
        var actions = new MachineActions(job.Connection, job.Runner);
        async Task Moved(Task<string?> action, decimal x, decimal y)
        {
            await Done(action);
            await job.Until(() => actions.WhyNot(MachineAction.SetOrigin) == null, "finished");
            Vector3m work = job.State.WorkPosition!.Value;
            Assert.InRange(work.X, x - 0.01m, x + 0.01m);
            Assert.InRange(work.Y, y - 0.01m, y + 0.01m);
        }

        await Moved(actions.Jog(5, 0, 1500), 5, 0);
        await Moved(actions.Jog(-2, 3, 1500), 3, 3);
        await Done(actions.SetOrigin());
        await job.Idle();
        await Moved(actions.JogTo(4, 4, 1500), 4, 4);
        await Moved(actions.GoToOrigin(1500), 0, 0);
        await Moved(actions.Frame(JobRig.File("M4 S100", "G0 X2 Y1", "G1 X6 F1000", "G1 Y4"), 1500), 2, 1);

        //Three jogs one after another, then a fourth when the first is finished
        await Done(actions.Jog(5, 0, 600));
        await Done(actions.Jog(5, 0, 600));
        await Done(actions.Jog(0, 5, 600));
        Assert.NotNull(await actions.Jog(0, 5, 600));
        await job.Until(() => actions.WhyNot(MachineAction.Jog) == null, "room");
        Assert.Equal(MachineState.Jog, job.State.Machine);
        actions.StopJogging();
        await job.Until(() => actions.WhyNot(MachineAction.SetOrigin) == null, "stopped");
        Assert.InRange(job.State.WorkPosition!.Value.X, 6.9m, 11.9m);

        //A stop at once, before GRBL has begun
        Vector3m before = job.Position;
        Task<string?> jog = actions.Jog(100, 0, 1500);
        actions.Stop();
        await jog;
        await job.Until(() => actions.WhyNot(MachineAction.SetOrigin) == null, "stopped at once");
        Assert.InRange(job.Position.X - before.X, 0, 5);
        Assert.All(job.Process.Recording(), r => Assert.Equal(0, r.Laser));

        Assert.Null(actions.StartLaserFrame(JobRig.File("M4 S100", "G0 X2 Y1", "G1 X6 F1000", "G1 Y4")));
        await job.Ends();
        Assert.Equal(JobPhase.Completed, job.Progress.Phase);
        int highest = job.Process.Recording().Max(r => r.Laser);
        Assert.InRange(highest, 1, 8);      //3% of 255
    }
}
