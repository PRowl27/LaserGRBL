using Core.GCode;
using Xunit;

namespace Core.Tests;

/// <summary>
/// What the comparison with the original cannot cover: its LoadFile needs Windows, and the port's times are more exact.
/// </summary>
public class GrblFileTests
{
    private readonly GrblFile file = new();

    [Fact]
    public void Load_ReplacesTheProgram()
    {
        Load("M3 S100\nG1 X50 Y50 F600");
        Load("M3 S200\nG1 X5 F600");

        Assert.Equal(2, file.Count);
        Assert.Equal(TimeSpan.FromSeconds(0.5), file.EstimatedTime);
        Assert.Equal((5m, 0m), (file.Range.MovingRange.X.Max, file.Range.MovingRange.Y.Max));
        Assert.Equal(200, file.Range.SpindleRange.S.Max);
    }

    [Fact]
    public void Load_WithAppend_ContinuesTheProgram()
    {
        Load("G91\nG1 X10 F600");
        Load("G1 X10", append: true);

        Assert.Equal(["G91", "G1 X10 F600", "G1 X10"], file.Select(c => c.Command));
        Assert.Equal(TimeSpan.FromSeconds(2), file.EstimatedTime);
        Assert.Equal(20, file.Range.MovingRange.X.Max);
    }

    [Fact]
    public void LoadFile_WhenTheFileDoesNotExist_GivesAnEmptyProgram()
    {
        Load("G1 X10 F600");
        file.LoadFile(Path.Combine(AppContext.BaseDirectory, "missing.nc"), append: false);

        Assert.Equal((0, TimeSpan.Zero), (file.Count, file.EstimatedTime));
    }

    /// <summary>The original only logs the error, so a job could run although part of it was never read.</summary>
    [Fact]
    public void Load_ReportsReadErrors()
    { Assert.Throws<IOException>(() => file.Load(new FailingReader(), append: false)); }

    /// <summary>Raster files have hundreds of thousands of lines, so the parsed words are not kept.</summary>
    [Fact]
    public void Load_ReleasesTheParsedWords()
    {
        Load("G1 X10 F600\n$H\nG1 X1 X2");
        Assert.DoesNotContain(file, c => c.JustBuilt);
    }

    [Fact]
    public void EstimatedTime_IsNotRoundedForEachCommand()
    {
        Load("G91\nG1 F3000\n" + string.Concat(Enumerable.Repeat("X0.085\n", 1000)));
        Assert.Equal(1.7, file.EstimatedTime.TotalSeconds, 3); // 1.7 ms each. The original rounds that to 2 ms.
    }

    private void Load(string text, bool append = false)
    { file.Load(new StringReader(text), append); }

    private sealed class FailingReader : TextReader
    {
        public override string ReadLine() => throw new IOException();
    }
}
