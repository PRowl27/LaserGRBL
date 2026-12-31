using System.Globalization;
using Xunit;

namespace Desktop.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("viewer-test").FullName;

    internal static readonly string Sample = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sailfish_point.nc");

    public void Dispose()
    { Directory.Delete(folder, true); }

    private string Write(string name, params string[] lines)
    {
        string file = Path.Combine(folder, name);
        File.WriteAllLines(file, lines);
        return file;
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("it-IT")] // decimal comma
    public async Task Sample_ShowsItsData(string culture)
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var model = new MainViewModel();
            await model.OpenAsync(Sample);
            Assert.Equal("sailfish_point.nc", model.FileName);
            Assert.Contains("sailfish_point.nc", model.Title);
            Assert.Equal("3060", model.Commands);
            Assert.Equal("21.6 × 25.6 mm", model.Size);
            Assert.Equal("-10.8 to 10.8 mm", model.RangeX);
            Assert.Equal("-14.9 to 10.7 mm", model.RangeY);
            Assert.Equal("0 to 500", model.Power);
            Assert.Equal("0:01:16", model.Time);
            Assert.Equal("Problems (0)", model.ProblemsTitle);
            Assert.False(model.IsUncertain);
            Assert.Equal("", model.Message);
            Assert.NotEmpty(model.Current!.Toolpath.Pieces);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public async Task LoadingAgainBeforeItIsReady_ShowsTheLastFile()
    {
        string large = Write("large.nc", ["M4 S1", "F600", .. Enumerable.Range(0, 300000).Select(i => $"G1 X{i % 100} Y{i % 70}")]);
        string small = Write("small.nc", "G0 X1");
        var model = new MainViewModel();

        Task first = model.OpenAsync(large);
        Task second = model.OpenAsync(small);
        await Task.WhenAll(first, second);

        Assert.Equal("small.nc", model.FileName);
        Assert.Equal("", model.Message);
    }

    [Fact]
    public async Task MissingFile_KeepsThePreviousOne()
    {
        var model = new MainViewModel();
        string file = Write("a.nc", "G0 X1");
        await model.OpenAsync(file);
        await model.OpenAsync(Path.Combine(folder, "missing.nc"));

        Assert.Equal("a.nc", model.FileName);
        Assert.NotNull(model.Current);
        Assert.StartsWith("Cannot open missing.nc: ", model.Message);

        File.WriteAllText(file, "G0 X1\nG0 X2\n");
        await model.ReloadAsync();
        Assert.Equal("2", model.Commands);
        Assert.Equal("", model.Message);
    }

    [Fact]
    public async Task Problems_AreExplained()
    {
        var model = new MainViewModel();
        await model.OpenAsync(Write("a.nc", "", "G1 X10", "G28"));
        Assert.Equal("Problems (1)", model.ProblemsTitle);
        Assert.Equal(["Line 2: G1 X10\nFeed rate has not yet been set or is undefined."], model.Problems);
        Assert.True(model.IsUncertain);
    }

    [Fact]
    public async Task ManyProblems_AreCutOff()
    {
        var model = new MainViewModel();
        await model.OpenAsync(Write("a.nc", [.. Enumerable.Repeat("G1 X10 " + new string('X', 1000), 250)]));
        Assert.Equal("Problems (250)", model.ProblemsTitle);
        Assert.Equal(201, model.Problems.Count);
        Assert.Equal("… and 50 more", model.Problems[^1]);
        Assert.True(model.Problems[0].Length < 250);
    }

    [Theory]
    [InlineData("", "–")]
    [InlineData("G0 X1", "0")]
    [InlineData("S500", "500")]
    public async Task Power_IsShownForEveryFile(string line, string expected)
    {
        var model = new MainViewModel();
        await model.OpenAsync(Write("a.nc", line));
        Assert.Equal(expected, model.Power);
        Assert.Equal("–", model.Size);
    }
}
