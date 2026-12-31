using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace Desktop;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType GCode = new(Texts.GCodeFiles) { Patterns = ["*.nc", "*.cnc", "*.tap", "*.gcode", "*.ngc"] };
    private static readonly FilePickerFileType All = new(Texts.AllFiles) { Patterns = ["*"] };

    internal MainViewModel Model { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = Model;

        OpenButton.Click += async (_, _) => await ChooseFileAsync();
        ReloadButton.Click += async (_, _) => await Model.ReloadAsync();
        FitButton.Click += (_, _) => PathView.Fit();
        PathView.PointerMovedTo += ShowPosition;
        DragDrop.AddDragOverHandler(this, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        DragDrop.AddDropHandler(this, OnDrop);
        Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Current))
                PathView.Show(Model.Current);
        };
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Cmd on macOS, Ctrl elsewhere
        KeyModifiers command = Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;
        if (e.Handled || e.KeyModifiers != command)
            return;

        if (e.Key == Key.O)
        {
            e.Handled = true;
            await ChooseFileAsync();
        }
        else if (e.Key == Key.R)
        {
            e.Handled = true;
            await Model.ReloadAsync();
        }
    }

    private async Task ChooseFileAsync()
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [GCode, All] });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
            await Model.OpenAsync(path);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        IStorageItem[] items = e.DataTransfer.TryGetFiles() ?? [];
        if (items.Length > 1)
            Model.Message = Texts.DropOneFile;
        else if (items.Length == 1 && items[0].TryGetLocalPath() is { } path)
            await Model.OpenAsync(path);
    }

    private void ShowPosition(Point? mm)
    {
        PositionText.Text = mm is { } p
            ? Texts.Position(p.X.ToString("0.00", CultureInfo.InvariantCulture), p.Y.ToString("0.00", CultureInfo.InvariantCulture))
            : "";
    }
}
