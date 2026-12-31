namespace Desktop;

/// <summary>Converts between millimeters, where Y points up, and pixels, where Y points down.</summary>
/// <param name="Scale">Pixels per mm.</param>
/// <param name="OriginX">The pixel position of X0.</param>
/// <param name="OriginY">The pixel position of Y0.</param>
public readonly record struct ViewTransform(double Scale, double OriginX, double OriginY)
{
    public const double MinScale = 0.05;
    public const double MaxScale = 2000;
    private const double UsedPart = 0.9; // leaves 5% free on each side
    private const double ScaleForNothing = 10;

    public double ToPixelX(double x) => OriginX + x * Scale;
    public double ToPixelY(double y) => OriginY - y * Scale;
    public double ToMmX(double x) => (x - OriginX) / Scale;
    public double ToMmY(double y) => (OriginY - y) / Scale;

    /// <summary>Shows an area, in mm, as large as possible and centered.</summary>
    public static ViewTransform Fit(double minX, double maxX, double minY, double maxY, double width, double height)
    {
        double scaleX = maxX > minX ? UsedPart * width / (maxX - minX) : double.PositiveInfinity;
        double scaleY = maxY > minY ? UsedPart * height / (maxY - minY) : double.PositiveInfinity;
        double scale = Math.Min(scaleX, scaleY);
        scale = double.IsInfinity(scale) ? ScaleForNothing : Math.Clamp(scale, MinScale, MaxScale);
        return new ViewTransform(scale, width / 2 - (minX + maxX) / 2 * scale, height / 2 + (minY + maxY) / 2 * scale);
    }

    /// <summary>Zooms, while the point at this pixel stays where it is.</summary>
    public ViewTransform ZoomAt(double x, double y, double factor)
    {
        double scale = Math.Clamp(Scale * factor, MinScale, MaxScale);
        double change = scale / Scale;
        return new ViewTransform(scale, x - (x - OriginX) * change, y - (y - OriginY) * change);
    }

    public ViewTransform Move(double x, double y) => this with { OriginX = OriginX + x, OriginY = OriginY + y };

    /// <summary>The same view with this many times as many pixels.</summary>
    public ViewTransform Enlarge(double factor) => new(Scale * factor, OriginX * factor, OriginY * factor);
}
