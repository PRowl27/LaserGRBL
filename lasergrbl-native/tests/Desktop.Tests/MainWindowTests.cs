using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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
