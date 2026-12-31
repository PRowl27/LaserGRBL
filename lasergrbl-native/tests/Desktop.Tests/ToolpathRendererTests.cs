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

    [Theory] // the eye is a gap of 0.5 mm without power, crossed by moves with the laser off
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public void EyeOfTheSample_StandsOut(bool dark, int pixelRatio)
    {
        var file = new GrblFile();
        file.LoadFile(MainViewModelTests.Sample, append: false);
        int size = 700 * pixelRatio;
        ViewTransform view = ViewTransform.Fit(-10.8, 10.8, -14.9, 10.7, 700, 700);
        using var bitmap = new SKBitmap(size, size);
        using var canvas = new SKCanvas(bitmap);
        new ToolpathRenderer(Toolpath.FromFile(file), file.Range.DrawingRange).Draw(canvas, size, size, view, pixelRatio, dark);

        SKColor background = ToolpathRenderer.Background(dark);
        double body = Average(2, 5.5), eye = Average(-1.55, 5.5);
        Assert.True(body > 4 * eye, $"body {body:0.0}, eye {eye:0.0}");

        //How much an area of 0.3 x 0.3 mm differs from the background
        double Average(double x, double y)
        {
            ViewTransform t = view.Enlarge(pixelRatio);
            double sum = 0;
            int count = 0;
            for (int py = (int)t.ToPixelY(y + 0.15); py <= t.ToPixelY(y - 0.15); py++)
                for (int px = (int)t.ToPixelX(x - 0.15); px <= t.ToPixelX(x + 0.15); px++, count++)
                {
                    SKColor c = bitmap.GetPixel(px, py);
                    sum += Math.Abs(c.Red - background.Red) + Math.Abs(c.Green - background.Green) + Math.Abs(c.Blue - background.Blue);
                }
            return sum / count;
        }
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
