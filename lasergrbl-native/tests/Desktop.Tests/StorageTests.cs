using System.Diagnostics;
using System.Globalization;
using Protocol;
using Xunit;

namespace Desktop.Tests;

/// <summary>Settings, traffic log and keeping the computer awake. Nothing touches the real settings.</summary>
public sealed class StorageTests : IDisposable
{
    private readonly string mFolder = Directory.CreateTempSubdirectory("storage-").FullName;
    private string SettingsPath => Path.Combine(mFolder, "LaserGRBL-native", "settings.json");
    private SettingsFile Settings => new(SettingsPath);

    public void Dispose() => Directory.Delete(mFolder, true);

    private static readonly AppSettings Changed = new()
    {
        Port = "/dev/cu.usbserial-1", BaudRate = 250000, JogStep = 0.1m, JogSpeed = 1500.5m, ClickToMove = true, LastFolder = "/Übung \"1\"",
        Window = new WindowPlace(-10.5, 20, 1200, 800), DisclaimerAccepted = new DateOnly(2026, 12, 31)
    };

    private void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, text);
    }

    //---------- Settings ----------

    [Theory]
    [InlineData("en-US")]
    [InlineData("it-IT")]
    [InlineData("ar-SA")]
    public void RoundTrip(string culture)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.Equal((new AppSettings(), null), Settings.Load());       //the folder does not exist yet
            Assert.Null(Settings.Save(Changed));
            Assert.Equal((Changed, null), Settings.Load());
            Assert.Null(Settings.Save(Changed with { Port = null }));
            Assert.Null(Settings.Load().Settings.Port);
        }
        finally { CultureInfo.CurrentCulture = previous; }
        string text = File.ReadAllText(SettingsPath);
        foreach (string part in new[] { "\"version\": 1", "\"jogStep\": 0.1", "\"jogSpeed\": 1500.5", "\"disclaimerAccepted\": \"2026-12-31\"", "\"x\": -10.5" }) Assert.Contains(part, text);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(SettingsPath)!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"version\": 1, \"port\": ")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{ \"version\": 1, \"jogStep\": \"much\" }")]
    [InlineData("{ \"version\": \"one\" }")]
    public void DamagedFile(string text)
    {
        Write(text);
        SettingsFile file = Settings;
        (AppSettings settings, string? message) = file.Load();
        Assert.Equal(new AppSettings(), settings);
        Assert.Contains("settings.bad.json", message);
        Assert.Equal(text, File.ReadAllText(Path.Combine(Path.GetDirectoryName(SettingsPath)!, "settings.bad.json")));
        Assert.False(File.Exists(SettingsPath));
        Assert.Null(file.Save(Changed));
        Assert.Equal((Changed, null), file.Load());
    }

    [Fact]
    public void NewerVersionIsNotOverwritten()
    {
        const string text = "{ \"version\": 2, \"jogStep\": { \"x\": 1 } }";
        Write(text);
        SettingsFile file = Settings;
        (AppSettings settings, string? message) = file.Load();
        Assert.Equal(new AppSettings(), settings);
        Assert.Contains("newer version", message);
        Assert.Null(file.Save(Changed));
        Assert.Equal(text, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void UnknownFieldsAndSenselessValues()
    {
        Write("{ /* by hand */ \"version\": 1, \"new\": [1], \"baudRate\": 0, \"jogStep\": -5, \"jogSpeed\": 0, \"clickToMove\": true, \"window\": { \"x\": 5 }, }");
        Assert.Equal((new AppSettings { ClickToMove = true }, null), Settings.Load());
    }

    [Fact]
    public void SavingFailsWithAMessage()
    {
        File.WriteAllText(Path.Combine(mFolder, "LaserGRBL-native"), "a file, not a folder");
        Assert.StartsWith("The settings could not be saved: ", Settings.Save(Changed));
    }

    //---------- Traffic log ----------

    private static readonly DateTimeOffset Start = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private static TrafficLine Line(double seconds, TrafficDirection direction, string text, TrafficNote note = TrafficNote.None) => new(Start.AddSeconds(seconds), direction, text, note);

    [Fact]
    public async Task LogHasTheFormatOfTheOriginal()
    {
        string folder = Path.Combine(mFolder, "logs");
        var log = new TrafficLog(folder, Start);
        log.Add(Line(0.001, TrafficDirection.Received, "Grbl 1.1h ['$' for help]"));
        log.Add(Line(1.5, TrafficDirection.Sent, "G1 X10"));
        log.Add(Line(1.6, TrafficDirection.Realtime, "0x18"));
        log.Add(Line(100, TrafficDirection.Received, "ok", TrafficNote.Late));
        await log.DisposeAsync();
        await log.DisposeAsync();
        log.Add(Line(101, TrafficDirection.Received, "after the end"));
        Assert.Equal("00000\t00000001\trx\tGrbl 1.1h ['$' for help]\n00001\t00001500\ttx\tG1 X10\n00002\t00001600\trt\t0x18\n00003\t00100000\trx\tok\tLate\n", File.ReadAllText(log.Path!));
        Assert.Null(log.Failure);
    }

    [Fact]
    public async Task LogCanBeReadWhileItIsWritten()
    {
        await using var log = new TrafficLog(mFolder, Start);
        log.Add(Line(1, TrafficDirection.Sent, "G1 X10"));
        for (int i = 0; i < 2000; i++)
        {
            if (log.Path != null)
            {
                using var reader = new StreamReader(new FileStream(log.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                if (reader.ReadToEnd().Contains("G1 X10")) return;
            }
            await Task.Delay(5);
        }
        Assert.Fail("The line does not arrive in the file.");
    }

    [Fact]
    public async Task LogKeepsTenFilesAndStopsWhenFull()
    {
        File.WriteAllText(Path.Combine(mFolder, "notes.txt"), "");
        File.WriteAllText(Path.Combine(mFolder, "2027-01-01 my own.txt"), "");
        for (int i = 0; i < 12; i++) await new TrafficLog(mFolder, Start.AddMinutes(i)).DisposeAsync();
        var log = new TrafficLog(mFolder, Start.AddMinutes(11), 100);       //the same minute again
        for (int i = 0; i < 20; i++) log.Add(Line(i, TrafficDirection.Sent, "G1 X10 Y10"));
        await log.DisposeAsync();

        string[] names = [.. Directory.GetFiles(mFolder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)];
        Assert.Equal(12, names.Length);
        Assert.Contains("notes.txt", names);
        Assert.Contains("2027-01-01 my own.txt", names);
        Assert.EndsWith(" (2).txt", log.Path);
        string[] lines = File.ReadAllLines(log.Path!);
        Assert.Equal(5, lines.Length);
        Assert.EndsWith("log\tThe file is full.", lines[^1]);
    }

    [Fact]
    public async Task ALogThatCannotBeWrittenDoesNotDisturb()
    {
        string file = Path.Combine(mFolder, "file");
        File.WriteAllText(file, "");
        var log = new TrafficLog(file, Start);
        log.Add(Line(0, TrafficDirection.Sent, "G1 X10"));
        await log.DisposeAsync();
        Assert.StartsWith("The traffic log could not be written: ", log.Failure);
    }

    //---------- Keeping awake ----------

    [Fact]
    public void KeepsAwakeOrSaysThatItDoesNot()
    {
        KeepAwake awake = KeepAwake.Begin();
        if (OperatingSystem.IsMacOS())
        {
            Assert.Null(awake.Warning);
            Assert.Contains(Assertions(), l => l.Contains("LaserGRBL: laser job"));
        }
        else if (OperatingSystem.IsWindows()) Assert.NotNull(awake.Warning);
        awake.Dispose();
        awake.Dispose();
        if (OperatingSystem.IsMacOS()) Assert.DoesNotContain(Assertions(), l => l.Contains("LaserGRBL: laser job"));
    }

    private static string[] Assertions()
    {
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/pmset", ["-g", "assertions"]) { RedirectStandardOutput = true })!;
        string text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return [.. text.Split('\n').Where(l => l.Contains($"pid {Environment.ProcessId}("))];
    }
}
