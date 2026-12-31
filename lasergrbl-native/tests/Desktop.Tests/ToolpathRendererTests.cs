using Core.GCode;
using SkiaSharp;
using Xunit;

namespace Desktop.Tests;

public class ToolpathRendererTests
{
    private const int Size = 1000;

    private static SKBitmap Draw(bool dark, params string[] lines)
    {
        var file = new GrblFile();
        file.Load(new StringReader(string.Join('\n', lines)), append: false);
        var bitmap = new SKBitmap(Size, Size);
        using var canvas = new SKCanvas(bitmap);
        new ToolpathRenderer(Toolpath.FromFile(file), file.Range.DrawingRange)
            .Draw(canvas, Size, Size, new ViewTransform(8, 53.5, 503.5), 1, dark);
        return bitmap;
    }

    private static bool IsReddish(SKColor color) => color.Red > color.Green + 40 && color.Red > color.Blue + 40;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Burn_IsDrawnWhereItIs(bool dark)
    {
        //a second line, so that the first is not covered by the edge of the drawn area
        using SKBitmap bitmap = Draw(dark, "M4 S100", "G0 Y10", "G1 X100 F600", "G0 Y20", "G1 X0", "G0 Y0", "G1 X100");
        int x = (int)(53.5 + 47 * 8), y = (int)(503.5 - 10 * 8);
        Assert.True(IsReddish(bitmap.GetPixel(x, y)), bitmap.GetPixel(x, y).ToString());
        Assert.False(IsReddish(bitmap.GetPixel(x, y - 40)), bitmap.GetPixel(x, y - 40).ToString());
    }

    [Fact]
    public void HigherPower_IsStrongerAndOnTop()
    {
        using SKBitmap bitmap = Draw(false, "M4 S1000", "G0 Y10", "G1 X50 F600", "G0 X100", "G1 X40 S100", "G0 Y30", "G1 X0", "G0 Y0", "G1 X90");
        int y = (int)(503.5 - 10 * 8);
        SKColor strong = bitmap.GetPixel((int)(53.5 + 30 * 8 + 4), y), both = bitmap.GetPixel((int)(53.5 + 45 * 8 + 4), y), weak = bitmap.GetPixel((int)(53.5 + 70 * 8 + 4), y);
        Assert.Equal(strong, both);
        Assert.True(weak.Green > strong.Green + 40);
    }

    [Fact]
    public void EmptyProgram_ShowsTheGrid()
    {
        using SKBitmap bitmap = Draw(false);
        Assert.True(bitmap.Pixels.Distinct().Count() > 2);
    }

    [Fact]
    public void Drawing_CanBeCancelled()
    {
        var file = new GrblFile();
        file.Load(new StringReader("G0 X1"), append: false);
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        Assert.Throws<OperationCanceledException>(() => new ToolpathRenderer(Toolpath.FromFile(file), file.Range.DrawingRange)
            .Draw(canvas, 10, 10, new ViewTransform(1, 0, 10), 1, false, new CancellationToken(true)));
    }
}
