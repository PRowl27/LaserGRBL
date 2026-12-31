using Core.GCode;
using Xunit;

namespace Core.Tests;

/// <summary>
/// Where the port follows GRBL 1.1h and not the original. D1 to D12 are the defects of the original that
/// docs/planning/phases/02b-gcode-parsing.md describes.
/// </summary>
public class GrblBehaviorTests
{
    private static readonly string Folder = AppContext.BaseDirectory;

    public static TheoryData<int, string> RecordedPrograms()
    {
        var data = new TheoryData<int, string>();
        foreach (string line in File.ReadLines(Path.Combine(Folder, "check-cases.expected.txt")).Skip(1))
            data.Add(int.Parse(line[..line.IndexOf('\t')]), line[(line.IndexOf('\t') + 1)..]);
        return data;
    }

    /// <summary>GRBL's own answers, recorded by ../SimulatedGrbl/record-check.sh. 0 means that it accepts every line.</summary>
    [Theory]
    [MemberData(nameof(RecordedPrograms))]
    public void Check_FindsTheSameFirstErrorAsGrbl(int error, string program)
    { Assert.Equal(error, Load(program.Split('|')).Select(c => c.Error).FirstOrDefault(e => e != null) ?? 0); }

    /// <summary>The errors by line, the time in seconds, and the drawn area as X min, X max, Y min and Y max.</summary>
    public static TheoryData<string, string, double, string> DefectFiles => new()
    {
        { "D1-second-g-or-m-word.nc", "", 1.0607 + 0.6 + 0.6, "60 70 50 50" }, // the machine position of G53 is unknown
        { "D2-inches.nc", "", 6 + 0.5388, "25.4 50.8 25.4 25.4" },
        { "D3-arc-with-radius.nc", "", 0.15 + Math.PI, "0 10 0 10" },
        { "D5-semicolon-in-comment.nc", "", 2, "0 20 0 0" },
        { "D6-arc-before-laser-on.nc", "", 0.15 + 2 * Math.PI + 0.2, "10 12 0 0" },
        { "D7-g10-offset.nc", "", 0.2121 + 0.5, "10 15 10 10" },
        { "D8-g92.1.nc", "", 0.15 + 0.5, "5 10 0 0" },
        { "D9-parsing-stops.nc", "1:2 2:2 3:2 4:1 5:25 6:2", 0, "" },
        { "D10-misread-numbers.nc", "1:1 2:1 3:1", 0, "" },
        { "D11-long-arc-in-one-quadrant.nc", "", 30.533, "0 25.6 0 35" },
        { "D12-start-of-cut.nc", "", 0.15 + 5 + 0.7537 + 5 + 1.0738 + 6, "-10 60 -10 5" },
    };

    [Theory]
    [MemberData(nameof(DefectFiles))]
    public void FilesThatTheOriginalMisreads_GiveTheRightResults(string name, string errors, double seconds, string drawn)
    {
        var file = new GrblFile();
        file.LoadFile(Path.Combine(Folder, "Fixtures", name), append: false);

        Assert.Equal(errors, string.Join(' ', file.Problems.Select(p => $"{p.LineNumber}:{p.ErrorCode}")));
        Assert.Equal(seconds, file.EstimatedTime.TotalSeconds, 0.01);
        ProgramRange.XYRange r = file.Range.DrawingRange;
        Assert.Equal(drawn, r.ValidRange ? FormattableString.Invariant($"{r.X.Min:0.###} {r.X.Max:0.###} {r.Y.Min:0.###} {r.Y.Max:0.###}") : "");
    }

    [Theory] // D1
    [InlineData("X50 Y50", "G90 G0 X50 Y50")]
    [InlineData("X60 Y50", "G90 G0 X50 Y50", "G1 X60 F1000")]
    public void EveryGWordOnALine_Counts(string position, params string[] lines)
    { Assert.Equal(position, PositionAfter(lines)); }

    [Fact] // D1
    public void EveryMWordOnALine_Counts()
    {
        GrblCommand.StatePositionBuilder state = StateAfter("M8 M3 S5");
        Assert.True(state.LaserBurning);
        Assert.Equal("M8 M3", new GrblCommand(state.GetSettledModals()).Command);
    }

    [Theory] // D2
    [InlineData("X25.4 Y0", "G20", "G0 X1")]
    [InlineData("X25.4 Y0", "G20 G0 X1")]
    [InlineData("X25.4 Y10", "G20 G0 X1", "G21 Y10")]
    [InlineData("X50.8 Y0", "G20 G91", "G0 X1", "X1")]
    [InlineData("X25.4 Y25.4", "G20 F10", "G2 X1 Y1 I1")]
    [InlineData("X25.4 Y25.4", "G20 F10", "G2 X1 Y1 R1")]
    [InlineData("X50.8 Y0", "G20", "G0 X1", "G92 X0", "G0 X1")]
    public void Inches_AreConverted(string position, params string[] lines)
    { Assert.Equal(position, PositionAfter(lines)); }

    [Fact] // D2
    public void Inches_ApplyToTheFeedRateButNotToThePower()
    {
        GrblCommand.StatePositionBuilder state = StateAfter("G20", "M3 S100", "G1 X1 F10");
        Assert.Equal((254m, 100m), (state.F.Number, state.S.Number));
        Assert.Equal("G20 M3", new GrblCommand(state.GetSettledModals()).Command);
    }

    [Theory] // D3
    [InlineData("G0 Y10", "G2 X10 Y0 R10 F600", 0, 10, 0, 10)]
    [InlineData("G0 Y10", "G3 X10 Y0 R10 F600", 0, 10, 0, 10)]
    [InlineData("G0 Y10", "G2 X10 Y0 R-10 F600", 0, 20, 0, 20)] // three quarters of the circle around X10 Y10
    [InlineData("G0 X0", "G2 X10 R5 F600", 0, 10, 0, 5)]
    public void RadiusOfAnArc_SetsItsCenter(string start, string arc, double xMin, double xMax, double yMin, double yMax)
    {
        ProgramRange.XYRange moved = Load(start, arc).Range.MovingRange;
        Assert.Equal([xMin, xMax, yMin, yMax], new[] { moved.X.Min, moved.X.Max, moved.Y.Min, moved.Y.Max }.Select(v => Math.Round((double)v, 9) + 0.0));
    }

    [Fact]
    public void D4_UpperCasingDoesNotDependOnTheSystemLanguage()
    {
        string sent = TestCulture.Run("tr-TR", () =>
        {
            Assert.Equal("İ", "i".ToUpper()); // or this test would prove nothing
            return new GrblCommand("g3 x0 y10 i-10 j0").SerialData;
        });
        Assert.Equal("G3X0Y10I-10J0\n", sent);

        string original = File.ReadAllText(Path.Combine(Folder, "Fixtures", "D4-lowercase.turkish.expected.txt"));
        Assert.Contains("G3X0Y10İ-10J0", original);
    }

    [Fact] // D5
    public void SemicolonInAComment_MeansNothing()
    { Assert.Equal("G1X10\n", Load("G1 (speed; fast) X10")[0].SerialData); }

    [Fact] // D6
    public void ArcWithTheLaserOff_IsNotDrawn()
    { Assert.Equal((10m, 12m), DrawnX("G0 X10", "G2 X10 I-10 F600", "M3 S100", "G1 X12")); }

    [Theory] // D7
    [InlineData("X10 Y10", "G0 X10 Y10", "G10 L20 P1 X0 Y0")]
    [InlineData("X15 Y10", "G0 X10 Y10", "G10 L20 P1 X0 Y0", "G0 X5")]
    [InlineData("X15 Y10", "G0 X10 Y10", "G10 L20 X0 Y0", "G0 X5")]
    [InlineData("X15 Y0", "G0 X10", "G92 X100", "G10 L20 P0 X0", "G0 X5")] // both offsets together make the position X0
    [InlineData("X95 Y0", "G0 X10", "G92 X100", "G10 L20 P0 X0", "G92.1", "G0 X-5")] // and here G10's alone is 100
    public void G10_SetsAnOffsetAndDoesNotMove(string position, params string[] lines)
    { Assert.Equal(position, PositionAfter(lines)); }

    [Fact] // D8
    public void G92Point1_ClearsTheOffset()
    { Assert.Equal("X5 Y0", PositionAfter("G0 X10", "G92 X0", "G92.1", "G1 X5 F600")); }

    [Theory] // D9 and D10
    [InlineData("G1 F600 Y1 X", 2)]
    [InlineData("G1 F600 Y1 X--5", 2)]
    [InlineData("G1 F600 Y1 X1.2.3", 1)]
    [InlineData("G1 F600 X1 X2", 25)]
    [InlineData("G1 F600 X1,5", 1)]
    [InlineData("G1 F600 X5-", 1)]
    [InlineData("G1 F600 X10*71", 1)]
    [InlineData("G91 G0 X10 M3 S5 X", 2)]
    public void RefusedLine_ChangesNothing(string line, int error)
    {
        var state = new GrblCommand.StatePositionBuilder();
        var cmd = new GrblCommand(line);
        Assert.Equal(TimeSpan.Zero, state.AnalyzeCommand(cmd, compute: true));

        Assert.Equal(error, cmd.Error);
        Assert.Equal("X0 Y0 F0 S0", $"{state.X} {state.Y} {state.F} {state.S}");
        Assert.Empty(state.GetSettledModals());
    }

    [Theory] // D11
    [InlineData("G0 X24 Y33", "G2 X23 Y34 I-4 J-3 F600", 10)] // almost a full circle with a radius of 5
    [InlineData("G0 X20 Y10.1", "G2 X25.6 Y15.7 J5.6 F600", 11.2)] // 270 degrees
    [InlineData("G0 X20 Y16.1", "G2 X25.6 Y21.7 J5.6 F600", 11.2)] // the same arc, 6 mm higher
    public void LongArc_CountsInFull(string start, string arc, double size)
    {
        ProgramRange.XYRange drawn = Load("M4 S100", start, arc).Range.DrawingRange;
        Assert.Equal(size, (double)drawn.Width, 9);
        Assert.Equal(size, (double)drawn.Height, 9);
    }

    [Theory] // D12
    [InlineData("M4 S100", "G0 X10", "G1 X60 F600")]
    [InlineData("M3 S0", "G0 X10", "G1 X60 S100 F600")]
    public void StartOfACut_IsDrawn(params string[] lines)
    { Assert.Equal((10m, 60m), DrawnX(lines)); }

    [Theory]
    [InlineData("M30")]
    [InlineData("M2")]
    public void EndOfTheProgram_ResetsTheModesButNotUnitsFeedAndPower(string end)
    {
        GrblCommand.StatePositionBuilder state = StateAfter("G20 G91 G18 G93 M3 M8 S5 F2", "G0 X1", "G94 F2", end);
        Assert.Equal("G1", state.MotionMode.ToString());
        Assert.Equal("G54 G17 G90 G94 G20 " + end + " M9 M5", new GrblCommand(state.GetSettledModals()).Command);
        Assert.Equal((2m, 5m), (state.F.Number, state.S.Number));
    }

    [Fact]
    public void CutOnTheLineThatEndsTheProgram_IsDrawn()
    { Assert.Equal((0m, 10m), DrawnX("M4 S5", "G1 X10 F600 M30")); }

    [Fact]
    public void InverseTimeFeed_IsTheTimeOfTheMove()
    { Assert.Equal(30, Load("G93 G1 X10 F2").EstimatedTime.TotalSeconds, 6); }

    [Theory]
    [InlineData(false, "X7 Y0", "G0 X5", "X7")]
    [InlineData(false, "X5 Y0", "G0 X5", "G54")]
    [InlineData(false, "X5 Y0", "G0 X5", "G53")]
    [InlineData(true, "X5 Y0", "G0 X5", "G28")]
    [InlineData(true, "X5 Y0", "G0 X5", "G30 X1")]
    [InlineData(true, "X5 Y0", "G0 X5", "G53 X1")]
    [InlineData(true, "X5 Y0", "G0 X5", "G55")]
    [InlineData(true, "X5 Y0", "G0 X5", "G10 L2 P1 X1")]
    [InlineData(true, "X5 Y0", "G0 X5", "G10 L20 P2 X1")]
    [InlineData(true, "X5 Y0", "G0 X5", "G10 L20 P0 X1 G55")]
    [InlineData(true, "X5 Y0", "G0 X5", "G38.2 X9 F10")]
    [InlineData(true, "X9 Y0", "G0 X5", "G18 G2 X9 I2 F10")]
    [InlineData(true, "X6 Y0", "G0 X5", "G28", "G0 X6")] // later lines do not make it certain again
    public void PositionsOfTheController_AreReported(bool uncertain, string position, params string[] lines)
    {
        Assert.Equal(position, PositionAfter(lines));
        Assert.Equal(uncertain, Load(lines).PositionIsUncertain);
    }

    [Fact]
    public void ArcFromAnUnknownPosition_IsNotCalledWrong()
    { Assert.Empty(Load("F600 G28", "G2 X10 Y0 I1").Problems); }

    [Theory]
    [InlineData("$J=G91G21X10F1000", "X11 Y1")]
    [InlineData("$J=G90G20X1F1000", "X25.4 Y1")]
    public void Jog_ReadsEveryGWord(string line, string position)
    {
        GrblCommand.StatePositionBuilder state = StateAfter("G0 X1 Y1");
        state.AnalyzeCommand(new JogCommand(line), compute: false);
        Assert.Equal(position, FormattableString.Invariant($"X{state.X.Number:0.###} Y{state.Y.Number:0.###}"));
    }

    [Fact]
    public void Problems_NameTheLineInTheFile()
    {
        GrblFile file = Load("G21", "", "%", "G5 X1 (what is this?)", "$H", "G0 X1", "M6");
        Assert.Equal([new GCodeProblem(4, "G5 X1 (WHAT IS THIS?)", 20), new GCodeProblem(7, "M6", 20)], file.Problems);
        Assert.Equal((true, 1), (file[1].IsProgramMarker, file[1].Error));

        file.Load(new StringReader("G41"), append: true); // the first problems stay
        Assert.Equal([4, 7, 1], file.Problems.Select(p => p.LineNumber));
        file.Load(new StringReader("G0 X1"), append: false);
        Assert.Empty(file.Problems);
    }

    [Theory]
    [InlineData("G0 X99999999999999999999999999999999999999")]
    [InlineData("G0 X1000000000000")]
    public void NumbersThatCouldOverflow_AreRefused(string line)
    { Assert.Equal(2, Load(line)[0].Error); }

    [Fact]
    public void ArcByRadiusWithoutMoveInItsPlane_HasNoLength()
    {
        GrblFile file = Load("M3 S5", "G91 G2 X5 Y5 R5 F600", "X0 R3 Z5");
        Assert.Empty(file.Problems);
        Assert.Equal(Load("M3 S5", "G91 G2 X5 Y5 R5 F600").EstimatedTime, file.EstimatedTime);
        Assert.Equal((0m, 5m), (file.Range.DrawingRange.X.Min, file.Range.DrawingRange.X.Max));
    }

    [Theory]
    [InlineData("G4 P999999999999")]
    [InlineData("G1 X999999999999 F0.000000001")]
    [InlineData("G93 G1 X1 F0.00000000000000000000000001")]
    [InlineData("G20 G2 X0 I999999999999 F0.000000001")]
    public void TimeTooLongToCount_IsTheLongestTime(string line)
    { Assert.Equal(TimeSpan.MaxValue, Load(line, "G4 P1", line).EstimatedTime); }

    [Theory] // The move still uses the offset that G92.1 clears. Confirmed with GRBL's own code
    [InlineData("X15 Y0", "G0 X10", "G92 X0", "G92.1 X5")]
    [InlineData("X7 Y0", "G0 X10", "G92 X0", "G92.1 X5", "X7")]
    public void G92Point1WithAxisWords_AlsoMoves(string position, params string[] lines)
    { Assert.Equal(position, PositionAfter(lines)); }

    [Theory]
    [InlineData(5, "G43.1 Z2", "G0 Z3")]
    [InlineData(53.8, "G20 G43.1 Z2", "G21 G0 Z3")]
    [InlineData(3, "G43.1 Z2", "G49", "G0 Z3")]
    [InlineData(1, "G43.1 Z2", "G92 Z0", "G0 Z1")]
    [InlineData(1, "G43.1 Z2", "G10 L20 P1 Z0", "G0 Z1")]
    public void ToolLength_MovesZ(double z, params string[] lines)
    { Assert.Equal(z, (double)StateAfter(lines).Z.Number, 0.0001); }

    [Fact]
    public void EmptyLine_KeepsTheFeedRateOfG93()
    { Assert.Equal(5, StateAfter("G93", "G1 X1 F5", "", "(comment)").F.Number); }

    [Fact]
    public void Load_CanBeCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            new GrblFile().Load(new StringReader(string.Concat(Enumerable.Repeat("G0 X1\n", 2000))), append: false, cancel: cancel.Token));
    }

    [Fact]
    public void Sample_HasNoProblems()
    {
        var file = new GrblFile();
        file.LoadFile(Path.Combine(Folder, "Fixtures", "sailfish_point.nc"), append: false);
        Assert.Empty(file.Problems);
        Assert.False(file.PositionIsUncertain);
        Assert.Equal(3060, file.Count);
        ProgramRange.XYRange r = file.Range.DrawingRange;
        Assert.Equal((-10.8m, 10.8m, -14.9m, 10.7m), (r.X.Min, r.X.Max, r.Y.Min, r.Y.Max));
    }

    private static GrblFile Load(params string[] lines)
    {
        var file = new GrblFile();
        file.Load(new StringReader(string.Join('\n', lines)), append: false);
        return file;
    }

    private static (decimal, decimal) DrawnX(params string[] lines)
    {
        ProgramRange.XYRange.Range x = Load(lines).Range.DrawingRange.X;
        return (x.Min, x.Max);
    }

    private static GrblCommand.StatePositionBuilder StateAfter(params string[] lines)
    {
        var state = new GrblCommand.StatePositionBuilder();
        foreach (string line in lines)
        {
            var cmd = new GrblCommand(line);
            state.AnalyzeCommand(cmd, compute: false);
            Assert.True(cmd.Error == null, $"{line}: error {cmd.Error}");
        }
        return state;
    }

    private static string PositionAfter(params string[] lines)
    {
        GrblCommand.StatePositionBuilder state = StateAfter(lines);
        return FormattableString.Invariant($"X{state.X.Number:0.###} Y{state.Y.Number:0.###}");
    }
}
