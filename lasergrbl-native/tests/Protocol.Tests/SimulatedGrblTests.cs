namespace Protocol.Tests;

/// <summary>The connection against GRBL's own firmware, in real time. Nothing here touches a real port.</summary>
public class SimulatedGrblTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static async Task<GrblConnection> Connect()
    {
        var connection = new GrblConnection(await SimulatedGrblProcess.Start(), TimeProvider.System);
        await connection.ConnectAsync().WaitAsync(Limit);
        return connection;
    }

    private static Task<CommandResult> Send(GrblConnection connection, string line) => connection.SendAsync(line, Limit);

    private static async Task<ControllerState> Until(GrblConnection connection, Func<ControllerState, bool> condition)
    {
        DateTime end = DateTime.UtcNow + Limit;
        while (!condition(connection.State))
        {
            Assert.True(DateTime.UtcNow < end, "Did not happen: " + connection.State);
            await Task.Delay(20);
        }
        return connection.State;
    }

    //Waits for a status that is newer than the last command
    private static async Task<ControllerState> Idle(GrblConnection connection)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.AddMilliseconds(300);
        return await Until(connection, s => s.Machine == MachineState.Idle && s.LastStatus > now && s.WorkPosition != null);
    }

    private static void Near(decimal expected, decimal? actual, decimal tolerance = 0.006m)
    { Assert.InRange(actual!.Value, expected - tolerance, expected + tolerance); }

    [SimulatedFact]
    public async Task ConnectsAndReadsEverything()
    {
        using GrblConnection connection = await Connect();
        ControllerState state = connection.State;
        Assert.Equal((ConnectionPhase.Ready, ControllerCompatibility.Supported, "1.1h.20190830"), (state.Phase, state.Compatibility, state.Version));
        Assert.Equal(34, state.Settings.Values.Count);
        Assert.False(state.Settings.LaserMode);
        Assert.Equal(1000, state.Settings.MaxPower);
        Assert.Contains("G54", state.Offsets.Keys);
        Assert.Contains("G54", state.ParserWords);
        Assert.Equal(128, state.ReceiveBuffer);
    }

    [SimulatedFact]
    public async Task MovesAndReportsErrors()
    {
        using GrblConnection connection = await Connect();
        await Send(connection, "G1 X10").IsError(22);
        await Send(connection, "G0 X10").IsOk();
        Near(10, (await Idle(connection)).MachinePosition!.Value.X);
        await Send(connection, "G92 X5").IsOk();
        ControllerState state = await Until(connection, s => s.WorkOffset?.X > 4.9m);
        Near(5, state.WorkPosition!.Value.X);
        Near(10, state.MachinePosition!.Value.X);
    }

    [SimulatedFact]
    public async Task UnlocksAfterAResetDuringMovement()
    {
        using GrblConnection connection = await Connect();
        await Send(connection, "G1 X20 F200").IsOk();
        await Until(connection, s => s.Machine == MachineState.Run);
        int greetings = 0, alarms = 0;
        connection.Traffic += t => { if (t.Text.StartsWith("Grbl")) greetings++; if (t.Text == "ALARM:3") alarms++; };
        Assert.True(connection.SendRealtime(RealtimeCommand.Reset));
        await Until(connection, s => greetings == 1 && s.Machine == MachineState.Alarm);
        Assert.Equal(1, alarms);
        Assert.Equal(1000, connection.State.Settings.MaxPower);
        await Send(connection, "G0 X1").IsError(9);
        await Send(connection, "$X").IsOk();
        await Idle(connection);
        await Send(connection, "G0 X1").IsOk();
    }

    [SimulatedFact]
    public async Task HoldResumeAndCancelJog()
    {
        using GrblConnection connection = await Connect();
        await Send(connection, "G1 X30 F500").IsOk();
        await Until(connection, s => s.Machine == MachineState.Run);
        connection.SendRealtime(RealtimeCommand.Hold);
        await Until(connection, s => s is { Machine: MachineState.Hold, SubState: 0 });
        connection.SendRealtime(RealtimeCommand.Resume);
        await Until(connection, s => s.Machine is MachineState.Run or MachineState.Idle);
        Near(30, (await Idle(connection)).MachinePosition!.Value.X);

        await Send(connection, "$J=G91 G21 X-25 F300").IsOk();
        await Until(connection, s => s.Machine == MachineState.Jog);
        connection.SendRealtime(RealtimeCommand.CancelJog);
        Assert.InRange((await Idle(connection)).MachinePosition!.Value.X, 5.1m, 30);
    }

    [SimulatedFact]
    public async Task SamePositionInEveryReportFormat()
    {
        using GrblConnection connection = await Connect();
        await Send(connection, "G10 L2 P1 X25.4 Y0 Z0").IsOk();
        await Send(connection, "G0 X50.8 Y25.4").IsOk();
        await Idle(connection);
        decimal y = 25.4m;
        foreach (string inches in new[] { "1", "0" })
            foreach (string format in new[] { "0", "1" })
            {
                await Send(connection, "$13=" + inches).IsOk();
                await Send(connection, "$10=" + format).IsOk();
                ControllerState state = await Idle(connection);
                state = await Until(connection, s => s is { WorkPosition: not null, MachinePosition: not null });
                Near(76.2m, state.MachinePosition!.Value.X);
                Near(50.8m, state.WorkPosition!.Value.X);
                Near(25.4m, state.WorkOffset!.Value.X);

                //During a movement the two positions must always differ by the offset, and the feed must be in mm
                y = y > 0 ? -5 : 25.4m;
                await Send(connection, FormattableString.Invariant($"G1 Y{y} F500")).IsOk();
                state = await Until(connection, s => s.Machine == MachineState.Run && s.Feed > 100);
                Near(25.4m, state.MachinePosition!.Value.X - state.WorkPosition!.Value.X);
                Assert.InRange(state.Feed!.Value, 100, 501);
                Near(y, (await Idle(connection)).WorkPosition!.Value.Y);
            }
    }

    [SimulatedFact]
    public async Task RestartsAfterRestoringSettingsAndCheckMode()
    {
        using GrblConnection connection = await Connect();
        int unexpected = 0;
        connection.Traffic += t => { if (t.Note == TrafficNote.Unexpected) unexpected++; };
        await Send(connection, "$30=500").IsOk();
        Assert.Equal(500, connection.State.Settings.MaxPower);
        await Send(connection, "$RST=$").IsOk();
        await Until(connection, s => s.Phase == ConnectionPhase.Ready && s.Settings.MaxPower == 1000);

        await Send(connection, "$C").IsOk();
        await Until(connection, s => s.Machine == MachineState.Check);
        await Send(connection, "$C").IsOk();
        await Until(connection, s => s is { Phase: ConnectionPhase.Ready, Machine: MachineState.Idle });
        Assert.Equal(0, unexpected);
    }

    [SimulatedFact]
    public async Task ManyLinesAtOnce()
    {
        using GrblConnection connection = await Connect();
        //Short moves, because GRBL takes its real time for them
        Task<CommandResult>[] all = [.. Enumerable.Range(0, 150).Select(i => connection.SendAsync(i % 10 == 9 ? "G41" : $"G1 X0.0{i % 7} Y0.0{i % 5} F5000", Timeout.InfiniteTimeSpan))];
        for (int i = 0; i < all.Length; i++)
        {
            CommandResult result = await all[i].WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Equal(i % 10 == 9 ? new GrblResponse.Error(20) : new GrblResponse.Ok(), result.Response);
        }
    }

    [SimulatedFact]
    public async Task EndOfTheProcessIsNoticed()
    {
        SimulatedGrblProcess process = await SimulatedGrblProcess.Start();
        using var connection = new GrblConnection(process, TimeProvider.System);
        await connection.ConnectAsync().WaitAsync(Limit);
        Task<CommandResult> command = connection.SendAsync("G4 P60", Timeout.InfiniteTimeSpan);
        process.Kill();
        await command.Is(CommandOutcome.NoAnswer, CommandFailure.Disconnected);
        Assert.Equal(ConnectionPhase.Failed, connection.State.Phase);
    }
}
