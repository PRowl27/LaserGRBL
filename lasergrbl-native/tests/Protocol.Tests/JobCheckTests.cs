using Core.GCode;

namespace Protocol.Tests;

public class JobCheckTests
{
    private static readonly string[] Good = ["M4 S500", "G1 X10 Y10 F400"];

    private static ControllerState State(params string[] settings)
    {
        ControllerState state = ControllerState.Initial.Apply(GrblResponseParser.Parse(ScriptedController.Grbl11));
        foreach (string setting in new[] { "$13=0", "$30=1000", "$31=0", "$32=1", "$110=500", "$111=600", "$130=300", "$131=200" }.Concat(settings))
            state = state.Apply(GrblResponseParser.Parse(setting));
        return state.Apply(GrblResponseParser.Parse("<Idle|MPos:0,0,0|FS:0,0|WCO:0,0,0>")) with { Phase = ConnectionPhase.Ready };
    }

    private static ControllerState Without(int setting)
    {
        GrblSettings settings = GrblSettings.Empty;
        foreach ((int number, string value) in State().Settings.Values)
            if (number != setting) settings = settings.With(number, value);
        return State() with { Settings = settings };
    }

    private static IReadOnlyList<JobIssue> Check(ControllerState state, params string[] lines) => JobCheck.Check(JobRig.File(lines.Length == 0 ? Good : lines), state);

    private static void Only(IReadOnlyList<JobIssue> issues, bool blocks, string text)
    {
        JobIssue issue = Assert.Single(issues);
        Assert.Equal(blocks, issue.Blocks);
        Assert.Contains(text, issue.Message);
    }

    [Fact]
    public void NothingToSay() => Assert.Empty(Check(State()));

    [Theory]
    [InlineData(ConnectionPhase.Disconnected, "No controller is connected")]
    [InlineData(ConnectionPhase.Failed, "No controller is connected")]
    [InlineData(ConnectionPhase.Connecting, "not ready")]
    [InlineData(ConnectionPhase.NotResponding, "does not answer")]
    public void Connection(ConnectionPhase phase, string text) => Only(Check(State() with { Phase = phase }), true, text);

    [Theory]
    [InlineData(MachineState.Unknown), InlineData(MachineState.Run), InlineData(MachineState.Hold), InlineData(MachineState.Jog), InlineData(MachineState.Alarm)]
    [InlineData(MachineState.Door), InlineData(MachineState.Check), InlineData(MachineState.Home), InlineData(MachineState.Sleep)]
    public void Machine(MachineState machine) => Only(Check(State() with { Machine = machine }), true, machine == MachineState.Unknown ? "not known" : machine.ToString());

    [Fact]
    public void Controller()
    {
        Only(Check(State() with { Compatibility = ControllerCompatibility.Unknown, CompatibilityReason = "It says: Hello" }), true, "It says: Hello");
        Only(Check(State() with { CommandOverdue = true }), true, "not answered");
    }

    [Fact]
    public void Settings()
    {
        Only(Check(State("$32=0")), true, "Set $32=1");
        Only(Check(Without(32)), true, "Set $32=1");
        Only(Check(Without(30)), true, "power range");
        Only(Check(Without(31)), true, "power range");
        Only(Check(Without(13)), true, "unit of the position");
        Only(Check(State("$30=100", "$31=100"), "M4 S100", "G1 X1 F100"), true, "$30=100 must be greater than $31=100");
        Assert.Contains(Check(State("$30=100", "$31=200")), i => i.Blocks && i.Message.Contains("full power all the time"));
    }

    [Theory]
    [InlineData(""), InlineData("%"), InlineData("(note)\n; note\n%")]
    public void NothingToSend(string text) => Assert.Contains(Check(State(), text.Split('\n')), i => i.Blocks && i.Message.Contains("nothing to send"));

    [Fact]
    public void Problems()
    {
        IReadOnlyList<JobIssue> issues = Check(State(), [.. Good, "", .. Enumerable.Repeat("G41", 25)]);
        Assert.All(issues, i => Assert.True(i.Blocks));
        Assert.Equal(21, issues.Count);
        Assert.Equal(4, issues[0].LineNumber);
        Assert.Contains("Line 4 would be refused: G41", issues[0].Message);
        Assert.Contains("5 more", issues[20].Message);
    }

    [Fact]
    public void ControllerCommands()
    {
        Only(Check(State(), [.. Good, "$H", "$32=0"]), true, "not sent: line 3, 4");
    }

    [Theory]
    [InlineData("G1 X301 F400", "301 × 10 mm on 300 × 200")]
    [InlineData("G1 X-10 Y191 F400\nY-10", "20 × 201 mm")]
    [InlineData("G28", "only the controller knows")]
    [InlineData("S1001", "S1001. The controller limits it to S1000")]
    [InlineData("G1 X20 F501", "501 mm/min")]
    public void Warnings(string line, string text) => Only(Check(State(), [.. Good, .. line.Split('\n')]), false, text);

    [Fact]
    public void MoreWarnings()
    {
        Only(Check(State(), "M4 S99", "G1 X1 F100"), false, "only 9.9%");
        Assert.Empty(Check(State(), "M4 S100", "G1 X1 F100"));
        Only(Check(State("$31=50"), [.. Good, "X2 S49", "X3 S50", "X4 S0", "X5 S1"]), false, "2 lines have a power below $31=50");
        Only(Check(State(), "G1 X1 F100"), false, "switches the laser on");
        Only(Check(State() with { PowerOverride = 110 }), false, "power 110%");
        Only(Check(State() with { PositionDoubtful = true }), false, "may be wrong since the last stop");
        Assert.Empty(Check(Without(130) with { }));
    }

    [Fact]
    public void FeedInInchesAndUnusedFeed()
    {
        Only(Check(State(), "G20", "M4 S500", "G1 X1 F20"), false, "508 mm/min");
        Assert.Empty(Check(State(), [.. Good, "G0 X0 F9000"]));
    }

    //S, $30, $31, step, percent
    [Theory]
    [InlineData(0, 1000, 0, 0, 0)]
    [InlineData(1, 1000, 0, 1, 0.1)]
    [InlineData(500, 1000, 0, 128, 50)]
    [InlineData(1000, 1000, 0, 255, 100)]
    [InlineData(2000, 1000, 0, 255, 100)]
    [InlineData(500, 10000, 0, 13, 5)]
    [InlineData(5000, 10000, 0, 128, 50)]
    [InlineData(0, 1000, 100, 0, 0)]
    [InlineData(50, 1000, 100, 1, 0.392)]
    [InlineData(100, 1000, 100, 1, 0.392)]
    [InlineData(500, 1000, 100, 113, 44.444)]
    [InlineData(550, 1000, 100, 128, 50)]
    [InlineData(0, 100, 100, 255, 100)]
    [InlineData(0, 100, 200, 255, 100)]
    [InlineData(50, 100, 200, 255, 100)]
    public void Power(int s, int max, int min, int step, double percent)
    {
        var scale = new PowerScale(max, min);
        Assert.Equal(step, scale.Step(s));
        Assert.Equal(percent, (double)scale.Percent(s), 3);
        Assert.Equal(max > min, scale.IsValid);
    }

    [Fact]
    public void PowerForAPercentage()
    {
        Assert.Equal(500, new PowerScale(1000, 0).PowerFor(50));
        Assert.Equal(5000, new PowerScale(10000, 0).PowerFor(50));
        Assert.Equal(550, new PowerScale(1000, 100).PowerFor(50));
        Assert.Equal(0, new PowerScale(1000, 100).PowerFor(0));
        Assert.True(new PowerScale(1000, 100).IsLowest(100));
        Assert.False(new PowerScale(1000, 100).IsLowest(101));
        Assert.False(new PowerScale(1000, 0).IsLowest(0));
    }
}
