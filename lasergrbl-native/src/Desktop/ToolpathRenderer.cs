using System.Globalization;
using Core.GCode;
using SkiaSharp;

namespace Desktop;

/// <summary>Draws a toolpath. It does not depend on Avalonia and can be used on any thread.</summary>
public class ToolpathRenderer
{
    private const int PowerGroups = 32;
    private const int PiecesPerCall = 8192;
    private const double MinGridDistance = 60;
    private const float TextSize = 11;

    private readonly Toolpath path;
    private readonly ProgramRange.XYRange drawn;

    //The pieces in the order they are drawn: travel first, then burning with rising power. Group n ends before ends[n]
    private readonly int[] order;
    private readonly int[] ends = new int[PowerGroups + 1];

    public ToolpathRenderer(Toolpath path, ProgramRange.XYRange drawn)
    {
        this.path = path;
        this.drawn = drawn;

        foreach (ToolpathPiece piece in path.Pieces)
            ends[Group(piece)]++;
        int[] next = new int[ends.Length];
        for (int i = 1; i < ends.Length; i++)
        {
            next[i] = ends[i - 1];
            ends[i] += ends[i - 1];
        }
        order = new int[path.Pieces.Count];
        for (int i = 0; i < order.Length; i++)
            order[next[Group(path.Pieces[i])]++] = i;
    }

    private static int Group(ToolpathPiece piece)
    { return piece.Kind == PieceKind.Travel ? 0 : 1 + piece.Power * PowerGroups / 256; }

    public static SKColor Background(bool dark)
    { return (dark ? Colors.Dark : Colors.Light).Background; }

    /// <param name="view">For a view without <paramref name="pixelRatio"/>.</param>
    /// <param name="pixelRatio">Pixels of the canvas per pixel of the view, 2 on many Mac screens.</param>
    public void Draw(SKCanvas canvas, int width, int height, ViewTransform view, double pixelRatio, bool dark, CancellationToken cancel = default)
    {
        Colors colors = dark ? Colors.Dark : Colors.Light;
        ViewTransform t = view.Enlarge(pixelRatio);
        using var font = new SKFont(SKTypeface.Default, (float)(TextSize * pixelRatio));

        canvas.Clear(colors.Background);
        DrawGrid(canvas, width, height, t, pixelRatio, colors, font);
        DrawPath(canvas, width, height, t, pixelRatio, colors, cancel);
        cancel.ThrowIfCancellationRequested();
        DrawSize(canvas, width, t, pixelRatio, colors, font);
    }

    private static void DrawGrid(SKCanvas canvas, int width, int height, ViewTransform t, double pixelRatio, Colors colors, SKFont font)
    {
        double step = GridStep(t.Scale / pixelRatio);
        using var grid = new SKPaint { Color = colors.Grid };
        using var axis = new SKPaint { Color = colors.Axis, StrokeWidth = (float)pixelRatio };
        using var text = new SKPaint { Color = colors.Text, IsAntialias = true };
        float gap = (float)(3 * pixelRatio);

        for (double i = Math.Ceiling(t.ToMmX(0) / step); i * step <= t.ToMmX(width); i++)
        {
            float x = (float)t.ToPixelX(i * step);
            canvas.DrawLine(x, 0, x, height, i == 0 ? axis : grid);
            canvas.DrawText(Number(i * step), x + gap, height - gap, font, text);
        }
        for (double i = Math.Ceiling(t.ToMmY(height) / step); i * step <= t.ToMmY(0); i++)
        {
            float y = (float)t.ToPixelY(i * step);
            canvas.DrawLine(0, y, width, y, i == 0 ? axis : grid);
            canvas.DrawText(Number(i * step), gap, y - gap, font, text);
        }
    }

    /// <summary>The mm between two lines of the grid: 1, 2 or 5 with any number of zeros.</summary>
    public static double GridStep(double scale)
    {
        for (double power = 1; ; power *= 10)
            foreach (int digit in new[] { 1, 2, 5 })
                if (digit * power * scale >= MinGridDistance)
                    return digit * power;
    }

    private void DrawPath(SKCanvas canvas, int width, int height, ViewTransform t, double pixelRatio, Colors colors, CancellationToken cancel)
    {
        SKPoint[] points = new SKPoint[2 * PiecesPerCall];
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };

        int start = 0;
        for (int group = 0; group < ends.Length; group++)
        {
            paint.Color = group == 0 ? colors.Travel : colors.Burn(group / (float)PowerGroups);
            paint.StrokeWidth = group == 0 ? 1 : (float)pixelRatio; // moves without the laser stay as thin as possible
            int count = 0;
            for (int i = start; i < ends[group]; i++)
            {
                ToolpathPiece piece = path.Pieces[order[i]];
                float x1 = (float)t.ToPixelX(piece.X1), y1 = (float)t.ToPixelY(piece.Y1);
                float x2 = (float)t.ToPixelX(piece.X2), y2 = (float)t.ToPixelY(piece.Y2);
                if (Math.Max(x1, x2) < -1 || Math.Min(x1, x2) > width + 1 || Math.Max(y1, y2) < -1 || Math.Min(y1, y2) > height + 1)
                    continue;

                points[count++] = new SKPoint(x1, y1);
                points[count++] = new SKPoint(x2, y2);
                if (count == points.Length)
                {
                    cancel.ThrowIfCancellationRequested();
                    canvas.DrawPoints(SKPointMode.Lines, points, paint);
                    count = 0;
                }
            }
            cancel.ThrowIfCancellationRequested();
            if (count > 0)
                canvas.DrawPoints(SKPointMode.Lines, points[..count], paint);
            start = ends[group];
        }
    }

    private void DrawSize(SKCanvas canvas, int width, ViewTransform t, double pixelRatio, Colors colors, SKFont font)
    {
        if (!drawn.ValidRange)
            return;

        float ratio = (float)pixelRatio;
        var rect = new SKRect((float)t.ToPixelX((double)drawn.X.Min), (float)t.ToPixelY((double)drawn.Y.Max),
            (float)t.ToPixelX((double)drawn.X.Max), (float)t.ToPixelY((double)drawn.Y.Min));
        rect.Inflate(3 * ratio, 3 * ratio); // does not cover the job
        using var dashes = SKPathEffect.CreateDash([5 * ratio, 4 * ratio], 0);
        using var line = new SKPaint { Color = colors.Size, Style = SKPaintStyle.Stroke, StrokeWidth = ratio, PathEffect = dashes };
        using var text = new SKPaint { Color = colors.Size, IsAntialias = true };

        canvas.DrawRect(rect, line);
        canvas.DrawText(Number((double)drawn.Width) + " mm", rect.MidX, rect.Top - 4 * ratio, SKTextAlign.Center, font, text);
        string height = Number((double)drawn.Height) + " mm";
        bool outside = rect.Right + 8 * ratio + font.MeasureText(height) <= width;
        canvas.DrawText(height, rect.Right + (outside ? 4 : -4) * ratio, rect.MidY, outside ? SKTextAlign.Left : SKTextAlign.Right, font, text);
    }

    private static string Number(double value)
    { return (value + 0.0).ToString("0.##", CultureInfo.InvariantCulture); } // + 0.0 turns -0 into 0

    private record Colors(SKColor Background, SKColor Grid, SKColor Axis, SKColor Text, SKColor Travel, SKColor Size, SKColor Laser)
    {
        public static readonly Colors Light = new(new(0xFFFFFFFF), new(0xFFEBEDF0), new(0xFF9AA3AE), new(0xFF7A838E),
            new(0xFFD9E5F3), new(0xFF2F7D4F), new(0xFFB3190B));

        public static readonly Colors Dark = new(new(0xFF1C1F23), new(0xFF2C3137), new(0xFF66707B), new(0xFF8E98A3),
            new(0xFF2A3B4D), new(0xFF6CC08B), new(0xFFFF7A5C));

        /// <summary>As in the original, weaker lines fade into the background. They never disappear completely.</summary>
        /// <param name="power">From 0 to 1.</param>
        public SKColor Burn(float power)
        { return Laser.WithAlpha((byte)(255 * (MinOpacity + (1 - MinOpacity) * power))); }

        private const float MinOpacity = 0.06f;
    }
}
