using Core.GCode;
using Xunit;

namespace Core.Tests;

/// <summary>
/// Defects of the original parser. docs/planning/phases/02b-gcode-parsing.md describes them. The port keeps all but D4
/// until the project owner decides otherwise, so these tests assert wrong results and say what GRBL does instead.
/// Fixing a defect means changing its test here and no longer comparing its fixture with the original.
/// </summary>
public class KnownDefectTests
{
    [Fact]
    public void D1_WordsAfterASecondGOrM_AreIgnored()
    {
        Assert.Equal("X0 Y0", PositionAfter("G90 G0 X50 Y50")); // GRBL: X50 Y50
        Assert.Equal("X60 Y0", PositionAfter("G90 G0 X50 Y50", "G1 X60 F1000")); // GRBL: X60 Y50
    }

    [Fact]
    public void D2_Inches_AreReadAsMillimeters()
    {
        Assert.Equal("X1 Y0", PositionAfter("G20", "G0 X1")); // GRBL: X25.4 Y0
    }

    [Fact]
    public void D3_RadiusOfAnArc_IsIgnored()
    {
        GrblFile file = Load("G0 Y10", "G2 X10 Y0 R10 F600");
        Assert.Equal(12.071m, file.Range.MovingRange.X.Max, 3); // GRBL: 10, a quarter circle
    }

    [Fact]
    public void D4_IsFixed_UpperCasingDoesNotDependOnTheSystemLanguage()
    {
        string sent = TestCulture.Run("tr-TR", () =>
        {
            Assert.Equal("İ", "i".ToUpper()); // or this test would prove nothing
            return new GrblCommand("g3 x0 y10 i-10 j0").SerialData;
        });
        Assert.Equal("G3X0Y10I-10J0\n", sent);

        string original = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "D4-lowercase.turkish.expected.txt"));
        Assert.Contains("G3X0Y10İ-10J0", original);
    }

    [Fact]
    public void D5_SemicolonInAComment_CutsOffTheRestOfTheLine()
    {
        Assert.Equal("G1\n", Load("G1 (speed; fast) X10")[0].SerialData); // GRBL reads the whole line: G1 X10
    }

    [Fact]
    public void D6_ArcWithTheLaserOff_CountsAsDrawnOnceTheLaserIsOn()
    {
        GrblFile file = Load("G0 X10", "G2 X10 I-10 F600", "M3 S100", "G1 X12");
        Assert.Equal(-10, file.Range.DrawingRange.X.Min, 9); // the laser draws from X10 to X12
    }

    [Fact]
    public void D7_OffsetSetWithG10_CountsAsAMove()
    {
        Assert.Equal("X0 Y0", PositionAfter("G0 X10 Y10", "G10 L20 P1 X0 Y0")); // GRBL: the machine stays at X10 Y10
    }

    [Fact]
    public void D8_G92Point1_DoesNotClearTheOffset()
    {
        Assert.Equal("X15 Y0", PositionAfter("G0 X10", "G92 X0", "G92.1", "G1 X5 F600")); // GRBL: X5 Y0
    }

    [Theory]
    [InlineData("G1 Y1 X", "X0 Y1")]
    [InlineData("G1 Y1 X--5", "X0 Y1")]
    [InlineData("G1 Y1 X1.2.3", "X0 Y1")]
    [InlineData("G1 X1 X2", "X1 Y0")]
    public void D9_InvalidLine_IsReadUpToTheMistake(string line, string position)
    {
        Assert.Equal(position, PositionAfter(line)); // GRBL rejects the line
    }

    [Theory]
    [InlineData("G1 X1,5", "X15 Y0")]
    [InlineData("G1 X5-", "X-5 Y0")]
    [InlineData("G1 X10*71", "X1071 Y0")]
    public void D10_InvalidNumber_IsReadAsAnotherNumber(string line, string position)
    {
        Assert.Equal(position, PositionAfter(line)); // GRBL rejects the line
    }

    [Theory]
    [InlineData("G0 X24 Y33", "G2 X23 Y34 I-4 J-3 F600", 1)] // almost a full circle with a radius of 5. GRBL: 10
    [InlineData("G0 X20 Y10.1", "G2 X25.6 Y15.7 J5.6 F600", 11.2)] // 270 degrees. This one is right
    [InlineData("G0 X20 Y16.1", "G2 X25.6 Y21.7 J5.6 F600", 5.6)] // the same arc, 6 mm higher. GRBL: 11.2
    public void D11_LongArcThatEndsInTheQuadrantWhereItStarts_CountsAsAShortOne(string start, string arc, double size)
    {
        ProgramRange.XYRange drawn = Load("M4 S100", start, arc).Range.DrawingRange;
        Assert.Equal(size, (double)drawn.Width, 9);
        Assert.Equal(size, (double)drawn.Height, 9);
    }

    [Theory]
    [InlineData("M4 S100", "G0 X10", "G1 X60 F600")]
    [InlineData("M3 S0", "G0 X10", "G1 X60 S100 F600")]
    public void D12_StartOfACut_IsNotCountedWhenTheLaserWasOffBefore(params string[] lines)
    {
        Assert.Equal(60, Load(lines).Range.DrawingRange.X.Min); // the laser draws from X10 to X60
    }

    private static GrblFile Load(params string[] lines)
    {
        var file = new GrblFile();
        file.Load(new StringReader(string.Join('\n', lines)), append: false);
        return file;
    }

    private static string PositionAfter(params string[] lines)
    {
        var state = new GrblCommand.StatePositionBuilder();
        foreach (string line in lines)
            state.AnalyzeCommand(new GrblCommand(line), compute: false);
        return $"{state.X} {state.Y}";
    }
}
