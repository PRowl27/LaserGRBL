namespace Protocol.Tests;

public class GrblTextsTests
{
    [Fact]
    public void KnownNumbers()
    {
        Assert.StartsWith("Feed rate", GrblTexts.Error(22));
        Assert.StartsWith("Reset while in motion.", GrblTexts.Alarm(3));
        Assert.Equal(("Laser-mode enable", "boolean"), (GrblTexts.Setting(32).Name, GrblTexts.Setting(32).Unit));
        Assert.StartsWith("Enables laser mode. Consecutive G1/2/3", GrblTexts.Setting(32).Description);
        Assert.Equal("X-axis maximum travel", GrblTexts.Setting(130).Name);
    }

    [Fact]
    public void UnknownNumbers()
    {
        Assert.Equal("Error 99", GrblTexts.Error(99));
        Assert.Equal("Alarm 99", GrblTexts.Alarm(99));
        Assert.Equal(("Setting 99", "", ""), GrblTexts.Setting(99));
        Assert.Equal("Alarm -1", GrblTexts.Alarm(-1));
    }
}
