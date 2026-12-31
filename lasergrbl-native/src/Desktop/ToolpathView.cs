using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Core.GCode;
using SkiaSharp;

namespace Desktop;

/// <summary>
/// Shows a toolpath. The wheel or a pinch zooms, dragging moves the view and a double click fits it. It never moves the
/// machine. The picture is drawn in the background; until it is ready, the last one is shown moved and scaled.
/// </summary>
public class ToolpathView : Control
{
    private const double ZoomPerWheelStep = 1.2;

    private sealed record Picture(WriteableBitmap Bitmap, ViewTransform View, Size Size);

    private MainViewModel.Document? document;
    private ViewTransform view = new(10, 0, 0);
    private bool fitted = true; // stays fitted when the size changes, until the user zooms or moves
    private Point? dragged;
    private TopLevel? topLevel;

    private Picture? picture;
    private CancellationTokenSource? drawing;
    private bool outdated;
    private bool running;

    /// <summary>The position of the pointer in mm, or null outside.</summary>
    public event Action<Point?>? PointerMovedTo;

    /// <summary>The background drawing that is running, if any.</summary>
    internal Task Drawing { get; private set; } = Task.CompletedTask;

    internal ViewTransform View => view;

    public ToolpathView()
    {
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => Redraw();
        DoubleTapped += (_, _) => Fit();
        PointerTouchPadGestureMagnify += (_, e) => ZoomAt(e.GetPosition(this), 1 + e.Delta.X);
    }

    public void Show(MainViewModel.Document? value)
    {
        document = value;
        Fit();
    }

    public void Fit()
    {
        ProgramRange? range = document?.File.Range;
        ProgramRange.XYRange? shown = range == null ? null : range.DrawingRange.ValidRange ? range.DrawingRange : range.MovingRange;
        fitted = true;
        view = shown is not { ValidRange: true }
            ? ViewTransform.Fit(0, 0, 0, 0, Bounds.Width, Bounds.Height)
            : ViewTransform.Fit((double)Math.Min(0, shown.X.Min), (double)Math.Max(0, shown.X.Max),
                (double)Math.Min(0, shown.Y.Min), (double)Math.Max(0, shown.Y.Max), Bounds.Width, Bounds.Height);
        Redraw();
    }

    private void ZoomAt(Point point, double factor)
    {
        if (factor <= 0)
            return;
        fitted = false;
        view = view.ZoomAt(point.X, point.Y, factor);
        Redraw();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (fitted)
            Fit();
        else
            Redraw();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomAt(e.GetPosition(this), Math.Pow(ZoomPerWheelStep, e.Delta.Y));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            dragged = e.GetPosition(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Point point = e.GetPosition(this);
        if (dragged is { } last && point != last)
        {
            dragged = point;
            fitted = false;
            view = view.Move(point.X - last.X, point.Y - last.Y);
            Redraw();
        }
        PointerMovedTo?.Invoke(new Point(view.ToMmX(point.X), view.ToMmY(point.Y)));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        dragged = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        dragged = null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        PointerMovedTo?.Invoke(null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        topLevel = TopLevel.GetTopLevel(this);
        if (topLevel != null)
            topLevel.ScalingChanged += OnScalingChanged; // for example after moving the window to another screen
        Redraw();
    }

    private void OnScalingChanged(object? sender, EventArgs e)
    { Redraw(); }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (topLevel != null)
            topLevel.ScalingChanged -= OnScalingChanged;
        topLevel = null;
        outdated = false;
        drawing?.Cancel();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush((uint)ToolpathRenderer.Background(IsDark)), new Rect(Bounds.Size));
        if (picture == null)
            return;

        double change = view.Scale / picture.View.Scale;
        // The part of the bitmap is stated because the short form shows only a quarter of it on a Retina screen
        context.DrawImage(picture.Bitmap, new Rect(picture.Bitmap.Size), new Rect(view.OriginX - picture.View.OriginX * change, view.OriginY - picture.View.OriginY * change,
            picture.Size.Width * change, picture.Size.Height * change));
    }

    private bool IsDark => ActualThemeVariant == ThemeVariant.Dark;

    private void Redraw()
    {
        InvalidateVisual();
        outdated = true;
        drawing?.Cancel();
        if (!running)
            Drawing = DrawUntilUpToDate();
    }

    private async Task DrawUntilUpToDate()
    {
        running = true;
        try
        {
            while (outdated)
            {
                outdated = false;
                double ratio = topLevel?.RenderScaling ?? 1;
                Size size = Bounds.Size;
                var pixels = new PixelSize((int)Math.Ceiling(size.Width * ratio), (int)Math.Ceiling(size.Height * ratio));
                if (pixels.Width <= 0 || pixels.Height <= 0)
                    return;

                (ViewTransform transform, bool dark, ToolpathRenderer renderer) = (view, IsDark, document?.Renderer ?? Nothing);
                using var cancel = new CancellationTokenSource();
                drawing = cancel;
                WriteableBitmap? bitmap = await Task.Run(() => Draw(renderer, pixels, ratio, transform, dark, cancel.Token));
                drawing = null;
                if (bitmap == null)
                    continue;

                Picture? old = picture;
                picture = new Picture(bitmap, transform, new Size(pixels.Width / ratio, pixels.Height / ratio));
                InvalidateVisual();
                old?.Bitmap.Dispose();
            }
        }
        finally
        {
            drawing = null;
            running = false;
        }
    }

    private static readonly ToolpathRenderer Nothing = new(Toolpath.FromFile(new GrblFile()), new ProgramRange.XYRange());

    private static WriteableBitmap? Draw(ToolpathRenderer renderer, PixelSize pixels, double ratio, ViewTransform view, bool dark, CancellationToken cancel)
    {
        var bitmap = new WriteableBitmap(pixels, new Vector(96, 96), // so that its Size is in pixels
             PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using ILockedFramebuffer frame = bitmap.Lock();
            var info = new SKImageInfo(pixels.Width, pixels.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using SKSurface surface = SKSurface.Create(info, frame.Address, frame.RowBytes);
            renderer.Draw(surface.Canvas, pixels.Width, pixels.Height, view, ratio, dark, cancel);
        }
        catch (OperationCanceledException)
        {
            bitmap.Dispose();
            return null;
        }
        return bitmap;
    }
}
