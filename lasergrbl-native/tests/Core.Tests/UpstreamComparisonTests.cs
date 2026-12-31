using System.Globalization;
using Xunit;

namespace Core.Tests;

/// <summary>
/// Compares the port with the original LaserGRBL. The *.expected.txt files hold the original's results, recorded by
/// ../UpstreamOracle/record.sh.
/// </summary>
public class UpstreamComparisonTests
{
    /// <summary>The original rounds the time of each command to a millisecond. The port does not.</summary>
    private const long HalfMillisecond = TimeSpan.TicksPerMillisecond / 2;

    /// <summary>For values that pass through double: .NET Framework rounds them to 15 digits, .NET 11 does not.</summary>
    private const double Millimeters = 1e-9;

    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    /// <summary>Turkish has its own casing rules, and Italian writes decimals with a comma. "" is the invariant culture.</summary>
    private static readonly string[] Cultures = ["", "tr-TR", "it-IT"];

    public static TheoryData<string, string> CasesInCultures()
    {
        var data = new TheoryData<string, string>();
        foreach (ParserCase c in ParserCase.All)
            foreach (string culture in Cultures)
                data.Add(c.Name, culture);
        return data;
    }

    [Theory]
    [MemberData(nameof(CasesInCultures))]
    public void Files_GiveTheSameResultsAsTheOriginal(string name, string culture)
    {
        ParserCase parserCase = ParserCase.All.Single(c => c.Name == name);
        AssertSame(name, TestCulture.Run(culture, () => ParserReport.ForFile(parserCase, Fixtures)));
    }

    /// <summary>The original does not know which lines GRBL refuses, so comparing them would prove nothing.</summary>
    [Fact]
    public void ComparedFiles_HaveOnlyLinesThatGrblAccepts()
    {
        foreach (ParserCase c in ParserCase.All)
        {
            var file = new Core.GCode.GrblFile();
            file.LoadFile(Path.Combine(Fixtures, c.File), append: false);
            Assert.True(file.All(cmd => cmd.Error == null), c.Name + ": " + string.Join(", ", file.Problems));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("tr-TR")]
    [InlineData("it-IT")]
    public void OtherMembers_GiveTheSameResultsAsTheOriginal(string culture)
    { AssertSame("api", TestCulture.Run(culture, ParserReport.ForApi)); }

    [Fact]
    public void EveryFixtureAndRecording_IsUsed()
    {
        Assert.Equal(ParserCase.All.Select(c => c.File).Concat(GrblBehaviorTests.DefectFiles.Select(f => (string)f[0])).Distinct().Order(), Files("*.nc"));
        Assert.Equal(ParserCase.All.Select(c => c.Name).Append("api").Append("D4-lowercase.turkish").Select(n => n + ".expected.txt").Order(),
            Files("*.expected.txt"));
    }

    /// <summary>Git may convert line endings. These fixtures would then still pass, but test nothing.</summary>
    [Fact]
    public void Fixtures_KeepTheirBytes()
    {
        static string Bytes(string file) => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(Fixtures, file)));

        Assert.Equal("G0 X1\r\n\r\n   \r\n  G0 X2  \r\nM3 S5 (note)\r\n", Bytes("crlf.nc"));
        Assert.Equal("G0 X1\rG0 X2\r\rM3 S5\r", Bytes("cr.nc"));
        Assert.Equal("\u00EF\u00BB\u00BFG0 X1\nG0 X2\n", Bytes("bom.nc"));
        Assert.Equal("G0 X1\nG0 X2", Bytes("no-final-newline.nc"));
        Assert.Equal((3050, 3065), (Bytes("sailfish_point.nc").Split("\r\n").Length - 1, Bytes("sailfish_point.nc").Split('\n').Length - 1));
    }

    private static IEnumerable<string> Files(string pattern)
    { return Directory.GetFiles(Fixtures, pattern).Select(f => Path.GetFileName(f)).Order(); }

    private static void AssertSame(string name, string report)
    {
        string[] expected = File.ReadAllLines(Path.Combine(Fixtures, name + ".expected.txt"))[1..]; // after the "do not edit" line
        string[] actual = report.TrimEnd('\n').Split('\n');
        Assert.Equal(expected.Length, actual.Length);

        long expectedOffset = 0, actualOffset = 0;
        for (int line = 0; line < expected.Length; line++)
        {
            string[] e = expected[line].Split('\t'), a = actual[line].Split('\t');
            Assert.Equal(e.Length, a.Length);

            bool isCommand = int.TryParse(e[0], out _);
            for (int i = 0; i < e.Length; i++)
            {
                string column = isCommand ? ParserReport.Columns[i] : e[0];
                bool same = e[i] == a[i];
                if (column == "ticks" && isCommand)
                {
                    same = IsSameTime(long.Parse(e[i]) - expectedOffset, long.Parse(a[i]) - actualOffset, 1);
                    (expectedOffset, actualOffset) = (long.Parse(e[i]), long.Parse(a[i]));
                }
                else if (column == "ticks" && i == 1)
                    same = IsSameTime(long.Parse(e[i]), long.Parse(a[i]), int.Parse(expected[0].Split('\t')[1]));
                else if (column == "arc" && a[i] == "-" && !e[Array.IndexOf(ParserReport.Columns, "flags")].Split(' ').Contains("arc"))
                    same = true; // defect D6: the original keeps the last arc until the next move
                else if (!same && column is "arc" or "moving" or "drawing")
                    same = AreSameNumbers(e[i], a[i]);

                Assert.True(same, $"{name}, line {line + 1}, {column}: the original gives {e[i]}, the port {a[i]}.\n{expected[line]}\n{actual[line]}");
            }
        }
    }

    // One tick more, because .NET 11 drops the fraction of a tick.
    private static bool IsSameTime(long expected, long actual, int commands)
    { return Math.Abs(expected - actual) <= commands * (HalfMillisecond + 1); }

    private static bool AreSameNumbers(string expected, string actual)
    {
        string[] e = expected.Split(' '), a = actual.Split(' ');
        return e.Length == a.Length && e.Zip(a).All(pair => pair.First == pair.Second
            || double.TryParse(pair.First, CultureInfo.InvariantCulture, out double x)
            && double.TryParse(pair.Second, CultureInfo.InvariantCulture, out double y)
            && Math.Abs(x - y) <= Millimeters);
    }
}
