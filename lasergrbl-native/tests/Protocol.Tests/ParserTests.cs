using System.Globalization;

namespace Protocol.Tests;

public class ParserTests
{
    public static TheoryData<string, GrblResponse> Lines => new()
    {
        { "ok", new GrblResponse.Ok() },
        { "error:22", new GrblResponse.Error(22) },
        { "error: Expected command letter", new GrblResponse.Error(0, "Expected command letter") },
        { "error:", new GrblResponse.Error(0) },
        { "ALARM:3", new GrblResponse.Alarm(3) },
        { "ALARM:", new GrblResponse.Alarm(0) },
        { "ALARM: Hard limit", new GrblResponse.Alarm(0) },
        { "Grbl 1.1h ['$' for help]", new GrblResponse.Greeting("Grbl 1.1h ['$' for help]", "Grbl", 1, 1, "h") },
        { "Grbl 0.9j ['$' for help]", new GrblResponse.Greeting("Grbl 0.9j ['$' for help]", "Grbl", 0, 9, "j") },
        { "Grbl 3.7 [FluidNC v3.7]", new GrblResponse.Greeting("Grbl 3.7 [FluidNC v3.7]", "Grbl", 3, 7, "") },
        { "GrblHAL 1.1f ['$' or '$HELP' for help]", new GrblResponse.Greeting("GrblHAL 1.1f ['$' or '$HELP' for help]", "GrblHAL", 1, 1, "f") },
        { "Grbl-Vigo:1.1f|Build:G-20170131", new GrblResponse.Greeting("Grbl-Vigo:1.1f|Build:G-20170131", "Grbl-Vigo", 1, 1, "f") },
        { "$110=500.000", new GrblResponse.Setting(110, "500.000") },
        { "$110=500.000 (x max rate, mm/min)", new GrblResponse.Setting(110, "500.000") },
        { "$N0=G21", new GrblResponse.Unknown("$N0=G21") },
        { "$32=", new GrblResponse.Unknown("$32=") },
        { "[VER:1.1h.20190830:]", new GrblResponse.Version("1.1h.20190830") },
        { "[OPT:V,15,128]", new GrblResponse.Options("V", 15, 128) },
        { "[OPT:VNM,35,254,3]", new GrblResponse.Options("VNM", 35, 254) },
        { "[OPT:V]", new GrblResponse.Unknown("[OPT:V]") },
        { "[G54:0.000,-1.500,2.000]", new GrblResponse.Offset("G54", new(0, -1.5m, 2)) },
        { "[G59:1.000,2.000,3.000]", new GrblResponse.Offset("G59", new(1, 2, 3)) },
        { "[G28:1.000,2.000,3.000]", new GrblResponse.Offset("G28", new(1, 2, 3)) },
        { "[G30:1.000,2.000,3.000]", new GrblResponse.Offset("G30", new(1, 2, 3)) },
        { "[G92:1.000,2.000,3.000]", new GrblResponse.Offset("G92", new(1, 2, 3)) },
        { "[TLO:1.500]", new GrblResponse.Offset("TLO", new(0, 0, 1.5m)) },
        { "[PRB:1.000,2.000,3.000:1]", new GrblResponse.Offset("PRB", new(1, 2, 3), true) },
        { "[PRB:0.000,0.000,0.000:0]", new GrblResponse.Offset("PRB", new(0, 0, 0), false) },
        { "[PRB:0.000,0.000,0.000]", new GrblResponse.Unknown("[PRB:0.000,0.000,0.000]") },
        { "[MSG:Caution: Unlocked]", new GrblResponse.Message("Caution: Unlocked") },
        { "[HLP:$$ $# $G $I $N]", new GrblResponse.Unknown("[HLP:$$ $# $G $I $N]") },
        { "[echo:G0X1]", new GrblResponse.Unknown("[echo:G0X1]") },
        { "[MSG:Caution", new GrblResponse.Unknown("[MSG:Caution") },
        { ">G0X0:ok", new GrblResponse.Unknown(">G0X0:ok") },
        { "OK", new GrblResponse.Unknown("OK") },
        { "ok ok", new GrblResponse.Unknown("ok ok") },
        { "", new GrblResponse.Empty() },
        { "  ", new GrblResponse.Empty() },
        { "<>", new GrblResponse.Unknown("<>") },
        { "<Idle", new GrblResponse.Unknown("<Idle") },
        { "<|MPos:1,2,3>", new GrblResponse.Unknown("<|MPos:1,2,3>") },
    };

    [Theory, MemberData(nameof(Lines))]
    public void EveryKindOfLine(string line, GrblResponse expected)
    { InEveryLanguage(() => Assert.Equal(expected, GrblResponseParser.Parse(line))); }

    [Fact]
    public void ParserState()
    {
        var state = Assert.IsType<GrblResponse.ParserState>(GrblResponseParser.Parse("[GC:G0 G54 G17 G21 G90 G94 M5 M9 T0 F0 S0]"));
        Assert.Equal(["G0", "G54", "G17", "G21", "G90", "G94", "M5", "M9", "T0", "F0", "S0"], state.Words);
    }

    [Fact]
    public void FullStatus()
    {
        InEveryLanguage(() =>
        {
            var status = Assert.IsType<GrblResponse.Status>(GrblResponseParser.Parse(
                "<Hold:1|Ov:110,50,90|MPos:1.500,-2.250,0.125,9.000|Bf:15,128|FS:500.5,1000|WCO:1.000,2.000,0.000|Ln:42|Pn:XYZ|A:SF|New:1>"));
            Assert.Equal((MachineState.Hold, 1, "Hold:1"), (status.State, status.SubState, status.StateText));
            Assert.Equal(new Vector3m(1.5m, -2.25m, 0.125m), status.MachinePosition);
            Assert.Null(status.WorkPosition);
            Assert.Equal(new Vector3m(1, 2, 0), status.WorkOffset);
            Assert.Equal((500.5m, 1000m), (status.Feed, status.Power));
            Assert.Equal((110, 50, 90), status.Overrides);
            Assert.Equal((15, 128), status.Buffer);
            Assert.Equal((42, "XYZ", "SF"), (status.LineNumber, status.Pins, status.Accessories));
        });
    }

    [Theory]
    [InlineData("<Idle|WPos:1,2>", MachineState.Idle, null)]
    [InlineData("<Run|F:100>", MachineState.Run, null)]
    [InlineData("<Jog>", MachineState.Jog, null)]
    [InlineData("<Alarm>", MachineState.Alarm, null)]
    [InlineData("<Check>", MachineState.Check, null)]
    [InlineData("<Home>", MachineState.Home, null)]
    [InlineData("<Sleep>", MachineState.Sleep, null)]
    [InlineData("<Hold:0>", MachineState.Hold, 0)]
    [InlineData("<Door:3>", MachineState.Door, 3)]
    [InlineData("<Tool>", MachineState.Unknown, null)]
    public void States(string line, MachineState state, int? subState)
    {
        var status = Assert.IsType<GrblResponse.Status>(GrblResponseParser.Parse(line));
        Assert.Equal((state, subState), (status.State, status.SubState));
    }

    [Fact]
    public void DamagedFieldsAreLeftOut()
    {
        var status = Assert.IsType<GrblResponse.Status>(GrblResponseParser.Parse(
            "<Idle|MPos:1.0,x,3|WCO:1|FS:5|Ov:1,2|Bf:a,b|Ln:-1|F:99999999999999999999999999999999|WPos:1,2,3,4,5,6,7|Pn>"));
        Assert.Equal(new GrblResponse.Status(MachineState.Idle, "Idle", null), status);
    }

    [Fact]
    public void RandomTextNeverThrows()
    {
        const string Characters = "<>[]|:,.$=0123456789-+ok erorALMGrblVPOsSFWCdle()\0\u00ff'\"";
        string[] starts = ["", "<Idle|MPos:", "[G54:", "[OPT:", "$1", "Grbl ", "error:", "ALARM:", "[PRB:", "<Run|FS:"];
        var random = new Random(4);
        InEveryLanguage(() =>
        {
            for (int i = 0; i < 10000; i++)
            {
                string line = starts[random.Next(starts.Length)]
                    + string.Concat(Enumerable.Range(0, random.Next(60)).Select(_ => Characters[random.Next(Characters.Length)]));
                GrblResponse response = GrblResponseParser.Parse(line);
                foreach (string inches in new[] { "0", "1" })
                    ControllerState.Initial.Apply(new GrblResponse.Setting(13, inches)).Apply(response);
            }
        });
    }

    private static void InEveryLanguage(Action test)
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "", "it-IT", "tr-TR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                test();
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
