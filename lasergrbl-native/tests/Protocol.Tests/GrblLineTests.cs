namespace Protocol.Tests;

public class GrblLineTests
{
    [Theory]
    [InlineData("G21\n")]
    [InlineData("\nG21")]
    [InlineData("G21\r")]
    [InlineData("G21\r\n")]
    [InlineData("G21\nM3 S1000")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("G2?1")]
    [InlineData("G21 (why?)")]
    [InlineData("G21 (stop!)")]
    [InlineData("G21 ~")]
    [InlineData("G\t21")]
    [InlineData("G21\u0018")]
    [InlineData("G21 (\u0085)")]
    [InlineData("G21 (é)")]
    [InlineData("G21 {")]
    public async Task RefusedLinesSendNothing(string line)
    {
        Assert.NotNull(GrblLine.Problem(line, 128));
        using Rig rig = await Rig.Connected();
        int before = rig.Controller.Bytes.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Send(line));
        Assert.Equal(before, rig.Controller.Bytes.Count);
    }

    [Fact]
    public void Lengths()
    {
        string line79 = "G1X" + new string('0', 76), line80 = line79 + "0";
        Assert.Null(GrblLine.Problem(line79, 128));
        Assert.NotNull(GrblLine.Problem(line80, 128));
        Assert.Null(GrblLine.Problem(line79 + "   (a comment)", 128));
        Assert.NotNull(GrblLine.Problem(line80 + " ; a comment", 128));
        Assert.Null(GrblLine.Problem("G21" + new string(' ', 123), 128));       //127 bytes with its end
        Assert.NotNull(GrblLine.Problem("G21" + new string(' ', 124), 128));    //128 bytes
        Assert.Null(GrblLine.Problem("(note)", 128));
        Assert.Null(GrblLine.Problem("$J=G91 G21 X10 F1000", 128));
    }

    [Theory]
    [InlineData("$13=1", true)]
    [InlineData("$N0=G21", true)]
    [InlineData("$I=text", true)]
    [InlineData("$RST=$", true)]
    [InlineData("$C", true)]
    [InlineData("G10 L2 P1 X0", true)]
    [InlineData("g90 g010.0 l20 p1 x0", true)]
    [InlineData("G28.1", true)]
    [InlineData("G 30.10", true)]
    [InlineData("$$", false)]
    [InlineData("$J=G91X1F100", false)]
    [InlineData("G1 X10 (G10)", false)]
    [InlineData("G28", false)]
    [InlineData("G1 X10 ; $13=1", false)]
    [InlineData("G92 X0", false)]
    public void LinesAfterWhichNothingMayFollow(string line, bool alone) => Assert.Equal(alone, GrblLine.Kind(line).Alone);

    [Fact]
    public void SettingsInALine()
    {
        Assert.Equal(new GrblResponse.Setting(13, "1"), GrblLine.Kind(" $ 13 = 1 (inches)").Setting);
        Assert.Equal(new GrblResponse.Setting(13, "1"), GrblLine.Kind("$013.0=1").Setting);
        Assert.Null(GrblLine.Kind("$J=X1").Setting);
    }
}
