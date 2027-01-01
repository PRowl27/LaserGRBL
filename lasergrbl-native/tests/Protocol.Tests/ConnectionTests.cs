namespace Protocol.Tests;

/// <summary>Connecting, restarts, the status query, and what each kind of controller may be sent.</summary>
public class ConnectionTests
{
    [Fact]
    public async Task ReadsTheControllerAfterItsGreeting()
    {
        using Rig rig = await Rig.Connected();
        Assert.Equal(["$I", "$$", "$G", "$#"], rig.Controller.Lines);
        Assert.Equal(0, rig.Controller.Count(RealtimeCommand.Reset));
        Assert.Equal((ControllerCompatibility.Supported, "1.1h.20190830", 128), (rig.State.Compatibility, rig.State.Version, rig.State.ReceiveBuffer));
        Assert.Equal((1000m, 0m, true), (rig.State.Settings.MaxPower, rig.State.Settings.MinPower, rig.State.Settings.LaserMode));
        Assert.Equal(MachineState.Idle, rig.State.Machine);
        Assert.NotNull(rig.State.WorkPosition);
        Assert.Equal(ConnectionPhase.Connecting, rig.States[0].Phase);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task LinesCanArriveInPieces(int size)
    {
        using Rig rig = await Rig.Connected(c => c.ReadSize = size);
        Assert.Equal(1000, rig.State.Settings.MaxPower);
        rig.Controller.SayRaw("<Run|MPos:1.000,2.000,3.000|FS:0,0>\n");
        rig.Controller.WaitUntilRead();
        Assert.Equal((MachineState.Run, 1m), (rig.State.Machine, rig.State.MachinePosition!.Value.X));
    }

    [Fact]
    public async Task ResetsAControllerThatIsSilent()
    {
        using var rig = new Rig();
        rig.Controller.AnswersReset = false;
        Task connecting = rig.Connection.ConnectAsync();
        rig.Advance(3.9);
        Assert.Equal(1, rig.Controller.Count(RealtimeCommand.Reset));
        rig.Controller.AnswersReset = true;
        rig.Advance(1);
        await connecting.WaitAsync(Rig.Seconds10);
        Assert.Equal(2, rig.Controller.Count(RealtimeCommand.Reset));
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
    }

    [Fact]
    public async Task FailsAfterTenSecondsOfSilence()
    {
        using var rig = new Rig();
        rig.Controller.AnswersReset = false;
        Task connecting = rig.Connection.ConnectAsync();
        rig.Advance(9.9);
        Assert.Equal(ConnectionPhase.Connecting, rig.State.Phase);
        rig.Advance(0.2);
        var error = await Assert.ThrowsAsync<IOException>(() => connecting.WaitAsync(Rig.Seconds10));
        Assert.Contains("does not answer", error.Message);
        Assert.Equal((ConnectionPhase.Failed, error.Message), (rig.State.Phase, rig.State.Failure));
        Assert.Equal(4, rig.Controller.Count(RealtimeCommand.Reset));
        Assert.True(rig.Controller.Closed);
    }

    [Fact]
    public async Task TextWithoutAKnownGreeting()
    {
        using var rig = new Rig();
        rig.Controller.Greeting = "Smoothie " + new string('x', 300);
        Task connecting = rig.Connection.ConnectAsync();
        rig.Advance(11);
        await connecting.WaitAsync(Rig.Seconds10);
        Assert.Equal((ConnectionPhase.Ready, ControllerCompatibility.Unknown), (rig.State.Phase, rig.State.Compatibility));
        Assert.StartsWith("Smoothie", rig.State.Greeting);
        Assert.Equal(200, rig.State.Greeting!.Length);
        Assert.Equal(["$I"], rig.Controller.Lines);
        Assert.Equal(0, rig.Controller.Count(RealtimeCommand.StatusQuery));
    }

    [Fact]
    public async Task WaitsForSilenceAfterTheGreeting()
    {
        using var rig = new Rig();
        Task connecting = rig.Connection.ConnectAsync();
        rig.Say(ScriptedController.Grbl11);
        rig.Advance(0.45);
        rig.Say("[MSG:'$H'|'$X' to unlock]");
        rig.Advance(0.09);
        Assert.Empty(rig.Controller.Lines);
        rig.Advance(0.02);
        Assert.Equal(4, rig.Controller.Lines.Count);
        await connecting.WaitAsync(Rig.Seconds10);
    }

    [Fact]
    public async Task QueriesRefusedDuringMovementAreRepeatedOnce()
    {
        using var rig = new Rig();
        rig.Controller.Status = "<Run|MPos:1.000,0.000,0.000|FS:0,0>";
        rig.Controller.Answer = l => l[0] == '$' ? ["error:8"] : ["ok"];
        Task connecting = rig.Connection.ConnectAsync();
        rig.Say(ScriptedController.Grbl11);
        rig.Advance(1);
        await connecting.WaitAsync(Rig.Seconds10);

        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.NotAllowed);
        Assert.Null(rig.Connection.TryBeginJob());
        Assert.Null(rig.State.MachinePosition);
        Assert.Equal(4, rig.Controller.Lines.Count);

        rig.Controller.Status = "<Idle|MPos:1.000,0.000,0.000|FS:0,0>";
        rig.Advance(3);
        Assert.Equal(8, rig.Controller.Lines.Count);

        //By hand it is always possible
        rig.Controller.Answer = _ => ["ok"];
        await rig.Send("$$").IsOk();
        Task<CommandResult> move = rig.Send("G0 X1");
        await move.IsOk();
    }

    [Fact]
    public async Task ASilentQueryBlocksUntilItsLateAnswer()
    {
        using var rig = new Rig();
        rig.Controller.Answer = l => l == "$$" ? null : ["ok"];
        Task connecting = rig.Connection.ConnectAsync();
        rig.Say(ScriptedController.Grbl11);
        rig.Advance(12);
        await connecting.WaitAsync(Rig.Seconds10);
        Assert.True(rig.State.CommandOverdue);
        Assert.Equal(["$I", "$$"], rig.Controller.Lines);

        rig.Controller.Answer = _ => ["ok"];
        rig.Say("ok");
        rig.Advance(1);
        Assert.False(rig.State.CommandOverdue);
        Assert.Equal(["$I", "$$", "$$", "$G", "$#"], rig.Controller.Lines);
        Assert.False(rig.State.Settings.ReportsInches);
    }

    [Fact]
    public async Task StatusIsAskedEvery200Milliseconds()
    {
        using Rig rig = await Rig.Connected();
        int before = rig.Controller.Count(RealtimeCommand.StatusQuery);
        rig.Advance(2);
        Assert.Equal(before + 10, rig.Controller.Count(RealtimeCommand.StatusQuery));
        rig.Controller.Status = null;
        rig.Advance(4.7);
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
        rig.Advance(0.5);
        Assert.Equal(ConnectionPhase.NotResponding, rig.State.Phase);
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.NotAllowed);
        rig.Say("<Idle>");
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
    }

    [Theory]
    [InlineData("$H")]
    [InlineData("$30=1000")]
    public async Task SilenceIsNormalWhileHomingAndWriting(string line)
    {
        using Rig rig = await Rig.Connected();
        rig.Controller.Status = null;
        rig.Controller.Answer = _ => null;
        Task<CommandResult> command = rig.Connection.SendAsync(line, TimeSpan.FromSeconds(120));
        rig.Advance(60);
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
        rig.Say("ok");
        await command.IsOk();
        rig.Advance(4);
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
        rig.Advance(2);
        Assert.Equal(ConnectionPhase.NotResponding, rig.State.Phase);
    }

    [Fact]
    public async Task SilenceIsNormalAfterALimitAlarm()
    {
        using Rig rig = await Rig.Connected();
        rig.Controller.Status = null;
        rig.Say("ALARM:1");
        rig.Advance(20);
        Assert.Equal((ConnectionPhase.Ready, MachineState.Alarm, 1), (rig.State.Phase, rig.State.Machine, rig.State.AlarmCode));
    }

    [Fact]
    public async Task OurOwnResetKeepsTheSettings()
    {
        using Rig rig = await Rig.Connected();
        rig.Controller.Lines.Clear();
        Assert.True(rig.Connection.SendRealtime(RealtimeCommand.Reset));
        rig.Controller.WaitUntilRead();
        Assert.Equal((ConnectionPhase.Ready, 1000m), (rig.State.Phase, rig.State.Settings.MaxPower));
        rig.Advance(2);
        Assert.Empty(rig.Controller.Lines);
        Assert.DoesNotContain(rig.Traffic, t => t.Note == TrafficNote.Unexpected);
        await rig.Send("G0 X1").IsOk();
    }

    [Fact]
    public async Task NothingIsSentBetweenAResetAndItsGreeting()
    {
        using Rig rig = await Rig.Connected(c => c.AnswersReset = false);
        rig.Connection.SendRealtime(RealtimeCommand.Reset);
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.ControllerRestarted);
        rig.Say(ScriptedController.Grbl11);
        await rig.Send("G0 X2").IsOk();
        Assert.Equal(["G0 X2"], rig.Controller.UserLines);
    }

    [Theory]
    [InlineData("$RST=$")]
    [InlineData(null)]
    public async Task OtherRestartsReadTheSettingsAgain(string? line)
    {
        using Rig rig = await Rig.Connected();
        if (line != null) await rig.Send(line).IsOk();
        rig.Controller.Lines.Clear();
        rig.Controller.Inches = "1";
        rig.Say(ScriptedController.Grbl11);
        Assert.Equal(ConnectionPhase.Connecting, rig.State.Phase);
        Assert.Null(rig.State.Settings.ReportsInches);
        rig.Advance(1);
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
        Assert.Equal(["$I", "$$", "$G", "$#"], rig.Controller.Lines);
        Assert.True(rig.State.Settings.ReportsInches);
        Assert.Equal(line == null, rig.Traffic.Any(t => t.Note == TrafficNote.Unexpected));
    }

    [Fact]
    public async Task EndOfCheckModeIsAnExpectedRestart()
    {
        using Rig rig = await Rig.Connected(c => c.Answer = l => l == "$C" ? ["[MSG:Disabled]", "ok", "", ScriptedController.Grbl11] : ["ok"]);
        await rig.Send("$C").IsOk();
        rig.Controller.WaitUntilRead();
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
        Assert.DoesNotContain(rig.Traffic, t => t.Note == TrafficNote.Unexpected);
    }

    [Fact]
    public async Task ResetWhileConnectingStartsAgain()
    {
        using var rig = new Rig();
        rig.Controller.Answer = l => l == "$$" ? null : ["ok"];
        Task connecting = rig.Connection.ConnectAsync();
        rig.Say(ScriptedController.Grbl11);
        rig.Advance(1);
        rig.Controller.Answer = _ => ["ok"];
        rig.Connection.SendRealtime(RealtimeCommand.Reset);
        rig.Advance(1);
        await connecting.WaitAsync(Rig.Seconds10);
        Assert.Equal(["$I", "$$", "$I", "$$", "$G", "$#"], rig.Controller.Lines);
    }

    [Fact]
    public async Task AnotherGreetingAfterARestartStopsMovement()
    {
        using Rig rig = await Rig.Connected();
        rig.Say("Grbl 1.3a ['$' for help]");
        rig.Advance(1);
        Assert.Equal((ConnectionPhase.Ready, ControllerCompatibility.Unsupported), (rig.State.Phase, rig.State.Compatibility));
        await rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.NotAllowed);
        Assert.Empty(rig.Controller.UserLines);
    }

    [Fact]
    public async Task VersionThatContradictsTheGreeting()
    {
        using Rig rig = await Rig.Connected(c => c.Version = "[VER:0.9j.20160316:]");
        Assert.Equal(ControllerCompatibility.Unknown, rig.State.Compatibility);
        Assert.Equal(["$I"], rig.Controller.Lines);
    }

    [Theory]
    [InlineData(ScriptedController.Grbl11, true)]
    [InlineData("Grbl 0.9j ['$' for help]", false)]
    [InlineData("GrblHAL 1.1f ['$' or '$HELP' for help]", false)]
    public async Task Permissions(string greeting, bool supported)
    {
        using Rig rig = await Rig.Connected(c => c.Greeting = greeting);
        Assert.Equal(supported ? 4 : 1, rig.Controller.Lines.Count);
        rig.Controller.Lines.Clear();

        string[] reading = ["$", "$$", "$I", "$G", "$#", "$N"];
        string[] changing = ["$30=1000", "$X", "$H", "$J=G91X1F100", "G0 X1", "M3 S100", "(note)", "$C", "$SLP", "$N0=G21"];
        foreach (string line in reading) await rig.Send(line).IsOk();
        foreach (string line in changing)
        {
            if (supported) await rig.Send(line).IsOk();
            else await rig.Send(line).Is(CommandOutcome.NotSent, CommandFailure.NotAllowed);
        }
        Assert.Equal(supported ? [.. reading, .. changing] : reading, rig.Controller.Lines);

        rig.Advance(2);
        Assert.Equal(supported, rig.Controller.Count(RealtimeCommand.StatusQuery) > 0);
        Assert.Equal(supported, rig.State.MachinePosition != null);
        Assert.Equal(supported, rig.Connection.TryBeginJob() != null);

        int bytes = rig.Controller.Bytes.Count;
        Assert.True(rig.Connection.SendRealtime(RealtimeCommand.Hold));
        Assert.True(rig.Connection.SendRealtime(RealtimeCommand.CancelJog));
        Assert.Equal(supported, rig.Connection.SendRealtime(RealtimeCommand.Resume));
        Assert.True(rig.Connection.SendRealtime(RealtimeCommand.Reset));
        Assert.Equal(supported ? [0x21, 0x85, 0x7E, 0x18] : [0x21, 0x85, 0x18], rig.Controller.Bytes.Skip(bytes));
    }

    [Fact]
    public async Task OnlyFiveRealtimeBytes()
    {
        using Rig rig = await Rig.Connected(c => { c.Status = null; c.AnswersReset = false; });
        for (int value = 0; value < 256; value++)
        {
            int before = rig.Controller.Bytes.Count;
            if (value is 0x18 or 0x21 or 0x3F or 0x7E or 0x85)
            {
                Assert.True(rig.Connection.SendRealtime((RealtimeCommand)value));
                Assert.Equal([(byte)value], rig.Controller.Bytes.Skip(before));
            }
            else
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => rig.Connection.SendRealtime((RealtimeCommand)value));
                Assert.Equal(before, rig.Controller.Bytes.Count);
            }
        }
    }

    [Fact]
    public async Task UnitChangesWithTheOk()
    {
        using Rig rig = await Rig.Connected(c => c.Status = null);
        rig.Controller.Answer = l => l.StartsWith("$13") ? null : ["ok"];
        rig.Say("<Idle|MPos:25.400,0.000,0.000|FS:0,0|WCO:0.000,0.000,0.000>");
        Task<CommandResult> change = rig.Send("$13=1");
        rig.Say("<Idle|MPos:50.800,0.000,0.000|FS:0,0>");
        Assert.Equal(50.8m, rig.State.MachinePosition!.Value.X);
        rig.Say("ok");
        await change.IsOk();
        Assert.Null(rig.State.MachinePosition);
        rig.Say("<Idle|MPos:3.0000,0.0000,0.0000|FS:0.0,0>");
        Assert.Equal(76.2m, rig.State.MachinePosition!.Value.X);
        Assert.Null(rig.State.WorkPosition);

        Task<CommandResult> back = rig.Send("$13=0");
        rig.Say("<Idle|MPos:1.0000,0.0000,0.0000|FS:0.0,0>");
        Assert.Equal(25.4m, rig.State.MachinePosition!.Value.X);
        rig.Say("ok", "<Idle|MPos:25.400,0.000,0.000|FS:0,0|WCO:0.000,0.000,0.000>");
        await back.IsOk();
        Assert.Equal(25.4m, rig.State.WorkPosition!.Value.X);
    }

    [Fact]
    public async Task CancellingConnectClosesTheConnection()
    {
        using var rig = new Rig();
        using var cancel = new CancellationTokenSource();
        Task connecting = rig.Connection.ConnectAsync(cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting.WaitAsync(Rig.Seconds10));
        Assert.Equal(ConnectionPhase.Disconnected, rig.State.Phase);
        Assert.True(rig.Controller.Closed);
        Assert.Empty(rig.Controller.Bytes);
    }

    [Fact]
    public async Task CancellingAfterConnectingDoesNothing()
    {
        using var rig = new Rig();
        using var cancel = new CancellationTokenSource();
        Task connecting = rig.Connection.ConnectAsync(cancel.Token);
        rig.Say(ScriptedController.Grbl11);
        rig.Advance(1);
        await connecting.WaitAsync(Rig.Seconds10);
        cancel.Cancel();
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
    }
}
