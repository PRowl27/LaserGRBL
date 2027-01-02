using System.Text.Json;

namespace Desktop;

/// <summary>What the application remembers. The defaults are for the first start.</summary>
public sealed record AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public string? Port { get; init; }
    public int BaudRate { get; init; } = Serial.SerialPorts.DefaultBaudRate;
    /// <summary>In mm.</summary>
    public decimal JogStep { get; init; } = 10;
    /// <summary>In mm/min.</summary>
    public decimal JogSpeed { get; init; } = 1000;
    public bool ClickToMove { get; init; }
    public string? LastFolder { get; init; }
    public WindowPlace? Window { get; init; }
    /// <summary>The day on which the user accepted the legal disclaimer.</summary>
    public DateOnly? DisclaimerAccepted { get; init; }

    /// <summary>A file can be edited by hand, so values that make no sense become the default.</summary>
    internal AppSettings Checked()
    {
        var defaults = new AppSettings();
        return this with
        {
            BaudRate = BaudRate > 0 ? BaudRate : defaults.BaudRate,
            JogStep = JogStep > 0 ? JogStep : defaults.JogStep,
            JogSpeed = JogSpeed > 0 ? JogSpeed : defaults.JogSpeed,
            Window = Window is { Width: > 0, Height: > 0 } ? Window : null
        };
    }
}

public sealed record WindowPlace(double X, double Y, double Width, double Height);

/// <summary>Reads and writes the settings as JSON. Neither ever throws because of the file.</summary>
public sealed class SettingsFile(string path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    { WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private bool mKeep;             //the file is not ours to overwrite

    /// <summary>The folder for everything that the application stores, such as ~/Library/Application Support/LaserGRBL-native.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "LaserGRBL-native");

    /// <returns>The settings, and a message for the user if the file could not be used.</returns>
    public (AppSettings Settings, string? Message) Load()
    {
        mKeep = false;
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (new AppSettings(), null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            mKeep = true;
            return (new AppSettings(), $"The settings could not be read: {e.Message} Changes are not saved.");
        }

        try
        {
            //A newer version may have other types, so its number is read first
            using (var document = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
                if (document.RootElement.TryGetProperty("version", out JsonElement version) && version.TryGetInt32(out int number) && number > AppSettings.CurrentVersion)
                {
                    mKeep = true;
                    return (new AppSettings(), "The settings are from a newer version of the application. Changes are not saved.");
                }
            return ((JsonSerializer.Deserialize<AppSettings>(text, Options) ?? throw new JsonException()).Checked(), null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            string bad = Path.ChangeExtension(path, ".bad.json");
            try { File.Move(path, bad, true); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
                mKeep = true;
                return (new AppSettings(), "The settings file is damaged and could not be renamed. Changes are not saved.");
            }
            return (new AppSettings(), $"The settings file was damaged. It is now called {Path.GetFileName(bad)}, and the settings are as at the first start.");
        }
    }

    /// <returns>Null, or why the settings were not saved.</returns>
    public string? Save(AppSettings settings)
    {
        if (mKeep) return null;     //Load has said so
        string temporary = path + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings with { Version = AppSettings.CurrentVersion }, Options));
            File.Move(temporary, path, true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "The settings could not be saved: " + e.Message; }
    }
}
