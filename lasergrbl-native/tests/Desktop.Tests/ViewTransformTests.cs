using Desktop;
using Xunit;

namespace Desktop.Tests;

public class ViewTransformTests
{
    [Fact]
    public void Fit_CentersAndLeavesSpace()
    {
        ViewTransform t = ViewTransform.Fit(0, 100, 0, 50, 1000, 1000);
        Assert.Equal(9, t.Scale, 1e-9);
        Assert.Equal(500, t.ToPixelX(50), 1e-9);
        Assert.Equal(500, t.ToPixelY(25), 1e-9);
        Assert.True(t.ToPixelY(50) < t.ToPixelY(0)); // Y points up
    }

    [Theory]
    [InlineData(0, 100, 5, 5, 9)]
    [InlineData(5, 5, 0, 100, 9)]
    [InlineData(5, 5, 5, 5, 10)]
    [InlineData(0, 1e9, 0, 1, ViewTransform.MinScale)]
    [InlineData(0, 1e-9, 0, 0, ViewTransform.MaxScale)]
    public void Fit_WorksForEverySize(double minX, double maxX, double minY, double maxY, double scale)
    { Assert.Equal(scale, ViewTransform.Fit(minX, maxX, minY, maxY, 1000, 1000).Scale, 1e-9); }

    [Theory]
    [InlineData(2)]
    [InlineData(0.5)]
    [InlineData(1e6)] // limited
    public void ZoomAt_KeepsThePointInPlace(double factor)
    {
        var before = new ViewTransform(7.3, 120, 410);
        ViewTransform after = before.ZoomAt(300, 200, factor);
        Assert.Equal(before.ToMmX(300), after.ToMmX(300), 1e-9);
        Assert.Equal(before.ToMmY(200), after.ToMmY(200), 1e-9);
        Assert.InRange(after.Scale, ViewTransform.MinScale, ViewTransform.MaxScale);
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(59, 2)]
    [InlineData(9, 10)]
    [InlineData(0.05, 2000)]
    public void Grid_LeavesEnoughSpace(double scale, double step)
    { Assert.Equal(step, ToolpathRenderer.GridStep(scale)); }
}
