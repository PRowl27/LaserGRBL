namespace Protocol.Tests;

/// <summary>What happens to a command that is cancelled, late or lost. The next command must always get its own answer.</summary>
public class LifecycleTests
{
    private static Task<Rig> Silent() => Rig.Connected(c => c.Answer = l => l is "$I" or "$$" or "$G" or "$#" ? ["ok"] : null);

    private static string Long(char c) => "G1X1(" + new string(c, 60) + ")";       //67 bytes with its end, so only one fits

    [Fact]
    public async Task AnswersBelongToTheOldestLine()
    {
        using Rig rig = await Silent();
        Task<CommandResult> a = rig.Send("G0 X1"), b = rig.Send("G41"), c = rig.Send("G0 X2");
        rig.Say("ok", ">G0X0:ok", "error:20", "[MSG:ok]");
        await a.IsOk();
        await b.IsError(20);
        Assert.False(c.IsCompleted);
        rig.Say("ok");
        await c.IsOk();
        rig.Say("ok");
        Assert.Equal(TrafficNote.Unexpected, rig.Traffic.Last(t => t.Text == "ok").Note);
    }

    [Fact]
    public async Task CancelWhileWaiting()
    {
        using Rig rig = await Silent();
        using var cancel = new CancellationTokenSource();
        Task<CommandResult> first = rig.Send(Long('a')), waiting = rig.Send(Long('b'), cancel.Token), last = rig.Send(Long('c'));
        cancel.Cancel();
        await waiting.Is(CommandOutcome.NotSent, CommandFailure.Cancelled);
        rig.Say("ok");
        rig.Say("error:20");
        await first.IsOk();
        await last.IsError(20);
        Assert.Equal([Long('a'), Long('c')], rig.Controller.UserLines);
    }

    [Fact]
    public async Task CancelAfterSending()
    {
        using Rig rig = await Silent();
        using var cancel = new CancellationTokenSource();
        Task<CommandResult> sent = rig.Send(Long('a'), cancel.Token), next = rig.Send(Long('b'));
        cancel.Cancel();
        await sent.Is(CommandOutcome.NoAnswer, CommandFailure.Cancelled);
        Assert.Single(rig.Controller.UserLines);        //its bytes still count
        Assert.Null(rig.Connection.TryBeginJob());
        rig.Say("ok");
        Assert.False(next.IsCompleted);
        Assert.Equal(TrafficNote.Late, rig.Traffic.Last(t => t.Text == "ok").Note);
        Assert.Equal(2, rig.Controller.UserLines.Length);
        rig.Say("error:20");
        await next.IsError(20);
    }

    [Fact]
    public async Task CancelAllOfFive()
    {
        using Rig rig = await Silent();
        using var cancel = new CancellationTokenSource();
        Task<CommandResult>[] sent = [.. Enumerable.Range(0, 5).Select(i => rig.Send("G0 X" + i, cancel.Token))];
        cancel.Cancel();
        foreach (Task<CommandResult> task in sent) await task.Is(CommandOutcome.NoAnswer, CommandFailure.Cancelled);
        Task<CommandResult> next = rig.Send("G41");
        rig.Say("ok", "ok", "ok", "ok", "ok", "error:20");
        await next.IsError(20);
    }

    [Fact]
    public async Task ACancelledTokenSendsNothing()
    {
        using Rig rig = await Silent();
        await rig.Send("G0 X1", new CancellationToken(true)).Is(CommandOutcome.NotSent, CommandFailure.Cancelled);
        Assert.Empty(rig.Controller.UserLines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Overdue(bool cancelledFirst)
    {
        using Rig rig = await Silent();
        using var cancel = new CancellationTokenSource();
        Task<CommandResult> late = rig.Send(Long('a'), cancel.Token), waiting = rig.Send(Long('b'));
        if (cancelledFirst) cancel.Cancel();
        rig.Advance(9.9);
        Assert.False(rig.State.CommandOverdue);
        rig.Advance(0.2);
        Assert.True(rig.State.CommandOverdue);
        await late.Is(CommandOutcome.NoAnswer, cancelledFirst ? CommandFailure.Cancelled : CommandFailure.TimedOut);
        await waiting.Is(CommandOutcome.NotSent, CommandFailure.CommandOverdue);
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.CommandOverdue);
        Assert.Null(rig.Connection.TryBeginJob());
        Assert.True(rig.Connection.SendRealtime(RealtimeCommand.Hold));
        int queries = rig.Controller.Count(RealtimeCommand.StatusQuery);
        rig.Advance(1);
        Assert.Equal(queries + 5, rig.Controller.Count(RealtimeCommand.StatusQuery));
        Assert.Equal(0, rig.Controller.Count(RealtimeCommand.Reset));

        rig.Say("ok");
        Assert.False(rig.State.CommandOverdue);
        Task<CommandResult> next = rig.Send("G41");
        rig.Say("error:20");
        await next.IsError(20);
        Assert.Equal([Long('a'), "G41"], rig.Controller.UserLines);
    }

    [Fact]
    public async Task ARestartEndsOverdue()
    {
        using Rig rig = await Silent();
        Task<CommandResult> late = rig.Send("G0 X1");
        rig.Advance(11);
        await late.Is(CommandOutcome.NoAnswer, CommandFailure.TimedOut);
        rig.Connection.SendRealtime(RealtimeCommand.Reset);
        rig.Controller.WaitUntilRead();
        Assert.False(rig.State.CommandOverdue);
        Task<CommandResult> next = rig.Send("G41");
        rig.Say("error:20");
        await next.IsError(20);
    }

    [Fact]
    public async Task TheTimeStartsWithSending()
    {
        using Rig rig = await Silent();
        Task<CommandResult> first = rig.Connection.SendAsync(Long('a'), Timeout.InfiniteTimeSpan), second = rig.Send(Long('b'));
        rig.Advance(60);
        Assert.False(first.IsCompleted || second.IsCompleted);
        rig.Say("ok");
        rig.Advance(9);
        Assert.False(second.IsCompleted);
        rig.Advance(2);
        await first.IsOk();
        await second.Is(CommandOutcome.NoAnswer, CommandFailure.TimedOut);
    }

    [Fact]
    public async Task ALateOkToTheUnitStillCounts()
    {
        using Rig rig = await Silent();
        rig.Controller.Status = null;
        using var cancel = new CancellationTokenSource();
        Task<CommandResult> change = rig.Send("$13=1", cancel.Token);
        cancel.Cancel();
        rig.Say("ok", "<Idle|MPos:1.0000,0.0000,0.0000|FS:0.0,0>");
        await change.Is(CommandOutcome.NoAnswer, CommandFailure.Cancelled);
        Assert.Equal(25.4m, rig.State.MachinePosition!.Value.X);
    }

    [Fact]
    public async Task ResetWithThreeSentCommands()
    {
        using Rig rig = await Silent();
        rig.Controller.AnswersReset = false;
        Task<CommandResult> a = rig.Send("G0 X1"), b = rig.Send("G0 X2"), c = rig.Send("G0 X3");
        Task<CommandResult> waiting = rig.Send("G0X4(" + new string('a', 110) + ")");
        rig.Connection.SendRealtime(RealtimeCommand.Reset);
        await waiting.Is(CommandOutcome.NotSent, CommandFailure.ControllerRestarted);
        rig.Say("ok");
        await a.IsOk();
        Assert.False(b.IsCompleted);
        rig.Say("ALARM:3", "", ScriptedController.Grbl11);
        await b.Is(CommandOutcome.NoAnswer, CommandFailure.ControllerRestarted);
        await c.Is(CommandOutcome.NoAnswer, CommandFailure.ControllerRestarted);
        Task<CommandResult> next = rig.Send("G41");
        rig.Say("error:20");
        await next.IsError(20);
    }

    [Fact]
    public async Task AnAlarmEndsOnlyWaitingCommands()
    {
        using Rig rig = await Silent();
        Task<CommandResult> sent = rig.Send(Long('a')), waiting = rig.Send(Long('b'));
        rig.Say("ALARM:5");
        await waiting.Is(CommandOutcome.NotSent, CommandFailure.Alarm);
        Assert.False(sent.IsCompleted);
        rig.Say("error:9");
        await sent.IsError(9);
        Task<CommandResult> unlock = rig.Send("$X");
        rig.Say("[MSG:Caution: Unlocked]", "ok", "<Idle>");
        await unlock.IsOk();
        Assert.Null(rig.State.AlarmCode);
    }

    [Theory]
    [InlineData("end")]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("dispose")]
    public async Task LosingTheConnectionEndsEverything(string how)
    {
        using Rig rig = await Silent();
        Task<CommandResult> sent = rig.Send(Long('a')), waiting = rig.Send(Long('b'));
        int bytes = rig.Controller.Bytes.Count;
        switch (how)
        {
            case "end": rig.Controller.BreakReading(); break;
            case "read": rig.Controller.BreakReading(new IOException("gone")); break;
            case "write": rig.Controller.FailWrites = true; Assert.False(rig.Connection.SendRealtime(RealtimeCommand.Hold)); break;
            case "dispose": rig.Connection.Dispose(); rig.Connection.Dispose(); break;
        }
        await sent.Is(CommandOutcome.NoAnswer, CommandFailure.Disconnected);
        await waiting.Is(CommandOutcome.NotSent, CommandFailure.Disconnected);
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.Disconnected);
        Assert.False(rig.Connection.SendRealtime(RealtimeCommand.Reset));
        Assert.Equal(how == "dispose" ? ConnectionPhase.Disconnected : ConnectionPhase.Failed, rig.State.Phase);
        Assert.Equal(how == "dispose", rig.State.Failure == null);
        Assert.Equal(bytes, rig.Controller.Bytes.Count);
        Assert.True(SpinWait.SpinUntil(() => rig.Controller.Closed, 5000));
    }

    [Fact]
    public async Task DisposeFromAnEventHandler()
    {
        using Rig rig = await Silent();
        Task<CommandResult> sent = rig.Send("G0 X1");
        rig.Connection.StateChanged += s => { if (s.Machine == MachineState.Alarm) rig.Connection.Dispose(); };
        rig.Controller.Say("ALARM:3");
        await sent.Is(CommandOutcome.NoAnswer, CommandFailure.Disconnected);
        Assert.True(SpinWait.SpinUntil(() => rig.States[^1].Phase == ConnectionPhase.Disconnected, 5000));
    }

    [Fact]
    public async Task DisposeWhileAWriteIsBlocked()
    {
        using Rig rig = await Silent();
        rig.Controller.BlockWrites = new ManualResetEventSlim();
        Task<CommandResult> sending = Task.Run(() => rig.Send("G0 X1"));
        Assert.True(rig.Controller.BlockWrites.Wait(5000));
        rig.Connection.Dispose();
        await sending.Is(CommandOutcome.NoAnswer, CommandFailure.Disconnected);
        Assert.Equal(ConnectionPhase.Disconnected, rig.State.Phase);
    }

    [Fact]
    public async Task BeforeConnecting()
    {
        using var rig = new Rig();
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.Disconnected);
        Assert.False(rig.Connection.SendRealtime(RealtimeCommand.Hold));
        Assert.Null(rig.Connection.TryBeginJob());
    }

    [Theory]
    [InlineData("G10 L2 P1 X0")]
    [InlineData("$30=1000")]
    public async Task NothingFollowsAWriteToMemory(string line)
    {
        using Rig rig = await Silent();
        Task<CommandResult> write = rig.Send(line), next = rig.Send("G0 X1");
        Assert.Equal([line], rig.Controller.UserLines);
        rig.Say("ok");
        Assert.Equal([line, "G0 X1"], rig.Controller.UserLines);
        rig.Say("ok");
        await write.IsOk();
        await next.IsOk();
    }

    [Fact]
    public async Task ShortLinesDoNotOvertake()
    {
        using Rig rig = await Silent();
        _ = rig.Send(Long('a'));
        _ = rig.Send(Long('b'));
        _ = rig.Send("G0");
        Assert.Equal([Long('a')], rig.Controller.UserLines);
        rig.Say("ok");
        Assert.Equal([Long('a'), Long('b'), "G0"], rig.Controller.UserLines);
    }

    [Fact]
    public async Task AJobExcludesSingleCommands()
    {
        using Rig rig = await Rig.Connected();
        JobLease job = rig.Connection.TryBeginJob()!;
        Assert.NotNull(job);
        Assert.Null(rig.Connection.TryBeginJob());
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.JobActive);
        Assert.True(rig.Connection.SendRealtime(RealtimeCommand.Hold));
        job.Dispose();
        await rig.Send("G0 X1").IsOk();
        Assert.NotNull(rig.Connection.TryBeginJob());
        job.Dispose();      //an old lease does not end a new job
        Assert.Null(rig.Connection.TryBeginJob());
    }

    [Fact]
    public async Task TwoHundredCommandsStayWithinTheBuffer()
    {
        using Rig rig = await Silent();
        Task<CommandResult>[] all = [.. Enumerable.Range(0, 200).Select(i => rig.Send($"G1 X{i} Y{i * 7} F{i + 1}"))];
        for (int i = 0; i < 200; i++) rig.Say("ok");
        foreach (Task<CommandResult> task in all) await task.IsOk();
        Assert.InRange(rig.Controller.MostUnanswered, 100, 127);
        Assert.Equal(200, rig.Controller.UserLines.Length);
    }

    [Fact]
    public async Task EightThreads()
    {
        //The answer shows which line it belongs to
        using Rig rig = await Rig.Connected(c => c.Answer = l => l[0] == '$' ? ["ok"] : ["error:" + l[1..]]);
        using var stop = new CancellationTokenSource();
        Task realtime = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                rig.Connection.SendRealtime(RealtimeCommand.Hold);
                Thread.Yield();
            }
        });
        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(async () =>
        {
            var tasks = new List<Task<CommandResult>>();
            for (int i = 0; i < 200; i++) tasks.Add(rig.Connection.SendAsync($"N{thread * 1000 + i}", Timeout.InfiniteTimeSpan));
            for (int i = 0; i < 200; i++) await tasks[i].IsError(thread * 1000 + i);
        }))).WaitAsync(TimeSpan.FromSeconds(60));
        stop.Cancel();
        await realtime;

        int[] numbers = [.. rig.Controller.UserLines.Select(l => int.Parse(l[1..]))];
        Assert.Equal(1600, numbers.Length);
        foreach (IGrouping<int, int> own in numbers.GroupBy(n => n / 1000)) Assert.Equal(own.Order(), own);
        Assert.InRange(rig.Controller.MostUnanswered, 1, 127);
    }

    [Fact]
    public async Task EverythingAtTheSameMoment()
    {
        var random = new Random(4);
        for (int round = 0; round < 100; round++)
        {
            Rig rig = await Silent();
            for (int i = 0; i < 100; i++)
            {
                using var cancel = new CancellationTokenSource();
                Task<CommandResult> first = rig.Send("G0 X1", cancel.Token), second = rig.Connection.SendAsync("G41", Timeout.InfiniteTimeSpan);
                bool last = i == 99;
                Action[] actions = [cancel.Cancel, () => rig.Controller.Say("ok", "error:20"), () => rig.Time.Advance(Rig.Seconds10, () => { }), () => { if (last) rig.Connection.Dispose(); }];
                random.Shuffle(actions);
                Parallel.Invoke(actions);

                CommandResult a = await first.Soon(), b = await second.Soon();
                Assert.True(a.Response is GrblResponse.Ok || a.Failure is CommandFailure.Cancelled or CommandFailure.TimedOut || (last && a.Failure == CommandFailure.Disconnected), a.ToString());
                Assert.True(b.Response == new GrblResponse.Error(20) || (last && b.Failure == CommandFailure.Disconnected), b.ToString());
                if (!last)
                {
                    rig.Controller.WaitUntilRead();
                    Assert.False(rig.State.CommandOverdue);
                }
            }
            rig.Dispose();
        }
    }
}
