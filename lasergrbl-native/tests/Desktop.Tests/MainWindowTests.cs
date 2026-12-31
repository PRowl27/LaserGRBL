using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Xunit;

namespace Desktop.Tests;

public static class TestApp
{
    // Without real drawing, captured images are empty
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}

/// <summary>Avalonia can only run once per process, so tests with a window share it and run one after another.</summary>
public sealed class HeadlessSession : IDisposable
{
    private readonly HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    public Task Run(Func<Task> test)
    { return session.Dispatch(async () => { await test(); return true; }, CancellationToken.None); }

    public void Dispose()
    { session.Dispose(); }
}

[CollectionDefinition(nameof(HeadlessSession))]
public class HeadlessCollection : ICollectionFixture<HeadlessSession> { }

/// <summary>The real window, on a screen that exists only in memory.</summary>
[Collection(nameof(HeadlessSession))]
public class MainWindowTests(HeadlessSession session)
{
    private static async Task<(MainWindow, ToolpathView)> OpenSample()
    {
        var window = new MainWindow();
        window.Show();
        await window.Model.OpenAsync(MainViewModelTests.Sample);
        ToolpathView view = window.GetVisualDescendants().OfType<ToolpathView>().Single();
        await view.Drawing;
        return (window, view);
    }

    private static HashSet<uint> ColorsOf(Window window, ToolpathView view)
    {
        using WriteableBitmap image = window.CaptureRenderedFrame()!;
        Point corner = view.TranslatePoint(default, window)!.Value;
        using ILockedFramebuffer frame = image.Lock();
        var colors = new HashSet<uint>();
        for (int y = (int)corner.Y; y < (int)(corner.Y + view.Bounds.Height); y++)
            for (int x = (int)corner.X; x < (int)(corner.X + view.Bounds.Width); x++)
                colors.Add((uint)Marshal.ReadInt32(frame.Address, y * frame.RowBytes + 4 * x));
        return colors;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Window_ShowsTheSample(bool dark) => session.Run(async () =>
    {
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        (MainWindow window, ToolpathView view) = await OpenSample();
        try
        {
            Assert.Contains("sailfish_point.nc", window.Title);
            Assert.True(ColorsOf(window, view).Count > 3);
        }
        finally { window.Close(); }
    });

    [Theory] // 2 is a Retina screen
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public Task Picture_IsWhereTheViewSaysAtEveryResolution(double scaling) => session.Run(async () =>
    {
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        (MainWindow window, ToolpathView view) = await OpenSample();
        try
        {
            window.SetRenderScaling(scaling);
            window.CaptureRenderedFrame()?.Dispose();
            await view.Drawing;
            AssertDrawnAreaIsInPlace(); // fitted

            Point pointer = view.TranslatePoint(new Point(300, 200), window)!.Value;
            window.MouseWheel(pointer, new Vector(0, -2));
            AssertDrawnAreaIsInPlace(); // the last picture, scaled
            await view.Drawing;
            AssertDrawnAreaIsInPlace();
        }
        finally { window.Close(); }

        //The body of the fish has a sharp edge at its right end, X10.8, around Y1
        void AssertDrawnAreaIsInPlace()
        {
            using WriteableBitmap image = window.CaptureRenderedFrame()!;
            using ILockedFramebuffer frame = image.Lock();
            Assert.Equal(Math.Round(window.Bounds.Width * scaling), frame.Size.Width, 1.0);
            Point corner = view.TranslatePoint(default, window)!.Value;
            Assert.True(Reddish(9, 1.5) > 0.2, "nothing burned inside the fish");
            Assert.Equal(0, Reddish(11.6, 1.5));
            Assert.Equal(0, Reddish(8, -10));

            double Reddish(double x, double y) // the part of an area of 0.6 x 0.6 mm
            {
                int count = 0, red = 0;
                for (int py = Pixel(corner.Y + view.View.ToPixelY(y + 0.3)); py <= Pixel(corner.Y + view.View.ToPixelY(y - 0.3)); py++)
                    for (int px = Pixel(corner.X + view.View.ToPixelX(x - 0.3)); px <= Pixel(corner.X + view.View.ToPixelX(x + 0.3)); px++, count++)
                    {
                        var c = Color.FromUInt32((uint)Marshal.ReadInt32(frame.Address, py * frame.RowBytes + 4 * px));
                        if (frame.Format == PixelFormat.Rgba8888) c = new Color(c.A, c.B, c.G, c.R);
                        if (c.R > c.G + 60) red++;
                    }
                return (double)red / count;
            }
            int Pixel(double position) => (int)(position * scaling);
        }
    });

    [Fact]
    public Task Mouse_ZoomsAtThePointerMovesAndFits() => session.Run(async () =>
    {
        (MainWindow window, ToolpathView view) = await OpenSample();
        try
        {
            ViewTransform fitted = view.View;
            var inView = new Point(300, 200);
            Point pointer = view.TranslatePoint(inView, window)!.Value;

            window.MouseMove(pointer);
            window.MouseWheel(pointer, new Vector(0, 1));
            Assert.True(view.View.Scale > fitted.Scale);
            Assert.Equal(fitted.ToMmX(inView.X), view.View.ToMmX(inView.X), 1e-6);

            ViewTransform zoomed = view.View;
            window.MouseDown(pointer, MouseButton.Left);
            window.MouseMove(pointer + new Point(50, -20));
            window.MouseUp(pointer + new Point(50, -20), MouseButton.Left);
            Assert.Equal(zoomed.Move(50, -20), view.View);
            window.MouseMove(pointer);
            Assert.Equal(zoomed.Move(50, -20), view.View); // the button is up

            string position = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PositionText").Text!;
            Assert.Matches(@"^X -?\d+\.\d\d  Y -?\d+\.\d\d mm$", position);

            view.Fit();
            Assert.Equal(fitted, view.View);
            await view.Drawing;
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Resizing_KeepsAFittedViewFitted() => session.Run(async () =>
    {
        (MainWindow window, ToolpathView view) = await OpenSample();
        try
        {
            double scale = view.View.Scale;
            window.Width += 300;
            window.Height += 300;
            window.CaptureRenderedFrame()?.Dispose(); // carries out the layout
            await view.Drawing;
            Assert.True(view.View.Scale > scale);
        }
        finally { window.Close(); }
    });
}
