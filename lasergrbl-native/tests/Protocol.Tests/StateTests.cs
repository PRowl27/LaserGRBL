namespace Protocol.Tests;

public class StateTests
{
    private static ControllerState After(string? inches, params string[] lines)
    {
        ControllerState state = ControllerState.Initial;
        if (inches != null) state = state.Apply(new GrblResponse.Setting(13, inches));
        return lines.Aggregate(state, (s, line) => s.Apply(GrblResponseParser.Parse(line)));
    }

    private static Vector3m V(decimal x, decimal y = 0, decimal z = 0) => new(x, y, z);

    private const string FirstInches = "<Idle|MPos:3.0000,1.0000,0.0000|FS:0.0,0|WCO:3.0000,0.0000,0.0000>";

    //Recorded from the simulated GRBL
    [Theory]
    [InlineData("1", FirstInches)]
    [InlineData("1", "<Idle|WPos:0.0000,1.0000,0.0000|FS:0.0,0|WCO:3.0000,0.0000,0.0000>")]
    [InlineData("0", "<Idle|MPos:76.200,25.400,0.000|FS:0,0|WCO:76.200,0.000,0.000>")]
    [InlineData("0", "<Idle|WPos:0.000,25.400,0.000|FS:0,0|WCO:76.200,0.000,0.000>")]
    public void SamePositionInBothUnits(string inches, string status)
    {
        ControllerState state = After(inches, status);
        Assert.Equal((V(76.2m, 25.4m), V(76.2m), V(0, 25.4m)), (state.MachinePosition!.Value, state.WorkOffset!.Value, state.WorkPosition!.Value));
        Assert.Equal(inches == "1" ? 0.005m : 0.001m, state.PositionTolerance);
    }

    [Fact]
    public void FieldsThatAreMissingKeepTheirConvertedValue()
    {
        ControllerState state = After("1", FirstInches, "<Run|MPos:3.0712,1.0000,0.0000|FS:15.4,0>");
        Assert.Equal((78.00848m, 76.2m, 391.16m), (state.MachinePosition!.Value.X, state.WorkOffset!.Value.X, state.Feed));

        state = state.Apply(GrblResponseParser.Parse("<Run|WPos:0.5000,1.0000,0.0000>"));
        Assert.Equal((88.9m, 76.2m, 391.16m), (state.MachinePosition!.Value.X, state.WorkOffset!.Value.X, state.Feed));

        state = state.Apply(GrblResponseParser.Parse("<Hold:0|MPos:3.5000,1.0000,0.0000|F:10.0>"));
        Assert.Equal((88.9m, 254m, 0m, 0), (state.MachinePosition!.Value.X, state.Feed, state.Power, state.SubState));

        state = state.Apply(GrblResponseParser.Parse("<Idle|WCO:1.0000,0.0000,0.0000>"));
        Assert.Equal((88.9m, 25.4m, 63.5m), (state.MachinePosition!.Value.X, state.WorkOffset!.Value.X, state.WorkPosition!.Value.X));

        ControllerState next = state.Apply(GrblResponseParser.Parse("<Idle>"));
        Assert.Equal((state.MachinePosition, state.WorkOffset, state.WorkPosition, state.Feed, state.Power),
            (next.MachinePosition, next.WorkOffset, next.WorkPosition, next.Feed, next.Power));
        Assert.Equal(500, next.Apply(GrblResponseParser.Parse("<Idle|FS:0.0,500>")).Power);

        for (int i = 0; i < 50; i++) state = state.Apply(GrblResponseParser.Parse("<Idle|MPos:3.5000,1.0000,0.0000|FS:0.0,0>"));
        Assert.Equal((25.4m, 63.5m), (state.WorkOffset!.Value.X, state.WorkPosition!.Value.X));
    }

    [Fact]
    public void PositionBeforeTheFirstOffset()
    {
        ControllerState work = After("1", "<Idle|WPos:1.0000,0.0000,0.0000>");
        Assert.Equal((null, null, V(25.4m)), (work.MachinePosition, work.WorkOffset, work.WorkPosition!.Value));
        work = work.Apply(GrblResponseParser.Parse("<Idle|WCO:1.0000,0.0000,0.0000>"));
        Assert.Equal(V(50.8m), work.MachinePosition);

        ControllerState machine = After("1", "<Idle|MPos:1.0000,0.0000,0.0000>");
        Assert.Equal((V(25.4m), null, null), (machine.MachinePosition!.Value, machine.WorkOffset, machine.WorkPosition));
    }

    [Fact]
    public void WithoutTheUnitThereIsNoPosition()
    {
        ControllerState state = After(null, FirstInches, "<Run|MPos:1.000,2.000,3.000|FS:100,500|Ov:110,100,100>", "[G54:1.000,2.000,3.000]", "[GC:G0 F10]");
        Assert.Equal((MachineState.Run, 500m, 110), (state.Machine, state.Power, state.FeedOverride));
        Assert.Null(state.MachinePosition);
        Assert.Null(state.WorkOffset);
        Assert.Null(state.WorkPosition);
        Assert.Null(state.Feed);
        Assert.Empty(state.Offsets);
        Assert.Empty(state.ParserWords);
    }

    [Fact]
    public void ChangingTheUnitClearsPositions()
    {
        ControllerState state = After("1", FirstInches, "[G54:1.0000,0.0000,0.0000]");
        Assert.NotNull(state.Apply(new GrblResponse.Setting(13, "1")).MachinePosition);
        state = state.Apply(new GrblResponse.Setting(13, "0"));
        Assert.Null(state.MachinePosition);
        Assert.Null(state.WorkOffset);
        Assert.Null(state.Feed);
        Assert.Empty(state.Offsets);
    }

    [Fact]
    public void OnlyLengthsAreConverted()
    {
        ControllerState state = After("1", "$110=500.000", "[G92:2.0000,0.0000,0.0000]", "[TLO:1.0000]", "[GC:G0 G20 F10.0 S500]");
        Assert.Equal(500, state.Settings.MaxRateX);
        Assert.Equal(50.8m, state.Offsets["G92"].X);
        Assert.Equal(25.4m, state.Offsets["TLO"].Z);
        Assert.Equal(["G0", "G20", "S500"], state.ParserWords.Where(w => w[0] != 'F'));
        Assert.Equal(254m, decimal.Parse(state.ParserWords.Single(w => w[0] == 'F')[1..], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void GreetingForgetsTheMovementButNotTheSettings()
    {
        ControllerState state = After("0", "ALARM:3", "$30=1000", "<Alarm|MPos:1.000,2.000,3.000|FS:5,6|WCO:1.000,0.000,0.000|Ov:50,50,50|Pn:X>");
        Assert.Equal((MachineState.Alarm, 3, "X"), (state.Machine, state.AlarmCode, state.Pins));
        state = state.Apply(GrblResponseParser.Parse(ScriptedController.Grbl11));
        Assert.Equal((MachineState.Unknown, null, "", 100), (state.Machine, state.AlarmCode, state.Pins, state.FeedOverride));
        Assert.Null(state.MachinePosition);
        Assert.Null(state.WorkOffset);
        Assert.Equal(1000, state.Settings.MaxPower);
    }

    [Theory]
    [InlineData("[OPT:V,15,254]", 254)]
    [InlineData("[OPT:V,15,63]", 128)]
    [InlineData("[OPT:V,15,1025]", 128)]
    public void ReceiveBuffer(string line, int expected) => Assert.Equal(expected, After(null, line).ReceiveBuffer);

    [Fact]
    public void SettingsThatWereNotReadAreUnknown()
    {
        GrblSettings settings = After(null, "$32=0", "$30=10000.", "$31=x").Settings;
        Assert.False(settings.LaserMode);
        Assert.Equal(10000, settings.MaxPower);
        Assert.Null(settings.MinPower);
        Assert.Null(settings.HomingEnabled);
        Assert.Null(settings.ReportsInches);
    }

    [Theory]
    [InlineData("Grbl 1.1h ['$' for help]", null, ControllerCompatibility.Supported)]
    [InlineData("Grbl 1.1f ['$' for help]", "1.1f.20170801", ControllerCompatibility.Supported)]
    [InlineData("Grbl 1.1", null, ControllerCompatibility.Supported)]
    [InlineData("Grbl 1.1h ['$' for help]", "1.1h.20190830", ControllerCompatibility.Supported)]
    [InlineData("Grbl 1.1h ['$' for help]", "V45.2", ControllerCompatibility.Supported)]
    [InlineData("Grbl 1.1h ['$' for help]", "0.9j.20160316", ControllerCompatibility.Unknown)]
    [InlineData("Grbl 1.1h ['$' for help]", "1.10", ControllerCompatibility.Unknown)]
    [InlineData("Grbl 0.9j ['$' for help]", null, ControllerCompatibility.Unsupported)]
    [InlineData("Grbl 1.0c ['$' for help]", null, ControllerCompatibility.Unsupported)]
    [InlineData("Grbl 1.3a ['$' for help]", null, ControllerCompatibility.Unsupported)]
    [InlineData("Grbl 3.7 [FluidNC v3.7.8 (wifi) '$' for help]", null, ControllerCompatibility.Unsupported)]
    [InlineData("GrblHAL 1.1f ['$' or '$HELP' for help]", null, ControllerCompatibility.Unsupported)]
    [InlineData("Grbl-Vigo:1.1f|Build:G-20170131-V3.0-20200720", null, ControllerCompatibility.Unsupported)]
    [InlineData("start", null, ControllerCompatibility.Unknown)]
    [InlineData("Smoothie", null, ControllerCompatibility.Unknown)]
    [InlineData(null, null, ControllerCompatibility.Unknown)]
    public void Compatibility(string? greeting, string? version, ControllerCompatibility expected)
    {
        (ControllerCompatibility state, string reason) = GrblCompatibility.Judge(greeting, version);
        Assert.Equal(expected, state);
        if (greeting != null && expected != ControllerCompatibility.Supported) Assert.Contains(greeting, reason);
    }
}
