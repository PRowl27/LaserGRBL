using System.Globalization;
using System.Text.RegularExpressions;
using Core.GCode;

namespace Protocol.Tests;

/// <summary>A job runner with a scripted controller that behaves as GRBL does, until the test changes something.</summary>
internal sealed partial class JobRig : IDisposable
{
    public readonly Rig Rig;
    public readonly JobRunner Runner;
    public readonly List<JobProgress> Progress = [];

    /// <summary>The state in the status.</summary>
    public string Machine = "Idle";
    /// <summary>All in the unit of the reports.</summary>
    public Vector3m Position, Offset;
    public readonly Dictionary<string, Vector3m> Systems = new() { ["G54"] = default, ["G55"] = default };
    public string System = "G54";
    public bool ReportsOffset = true;
    /// <summary>If false, the test answers the lines of the file and the footer itself.</summary>
    public bool Answers = true;
    /// <summary>What changes at a reset, after the usual things.</summary>
    public Action? OnReset;
    /// <summary>If true, the controller does nothing at ! and ~.</summary>
    public bool IgnoresHold;
    public readonly bool Inches;

    private JobRig(Rig rig, bool inches)
    {
        Rig = rig;
        Inches = inches;
        Runner = new JobRunner(rig.Connection, rig.Time);
        Runner.ProgressChanged += Progress.Add;
    }

    public static async Task<JobRig> Create(Action<JobRig>? prepare = null, bool inches = false, string system = "G54")
    {
        Rig rig = await Rig.Connected(c => c.Inches = inches ? "1" : "0");
        var job = new JobRig(rig, inches) { System = system };
        rig.Controller.OnCommand = job.OnCommand;
        rig.Controller.Answer = job.Answer;
        prepare?.Invoke(job);
        job.Update();
        rig.Advance(0.5);
        return job;
    }

    [GeneratedRegex("^G92X(.*)Y(.*)Z(.*)$")]
    private static partial Regex Origin();

    private decimal Unit => Inches ? 25.4m : 1;

    private string[]? Answer(string line)
    {
        if (line == "$G") return [$"[GC:G0 {System} G17 G21 G90 G94 M5 M9 T0 F0 S0]", "ok"];
        if (Origin().Match(line) is { Success: true } g92)
        {
            decimal Number(int i) => decimal.Parse(g92.Groups[i].Value, CultureInfo.InvariantCulture) / Unit;
            Offset = Position - new Vector3m(Number(1), Number(2), Number(3));
            Update();
        }
        if (Systems.TryGetValue(line, out Vector3m offset))
        {
            Offset = Offset - Systems[System] + offset;
            System = line;
            Update();
        }
        return Answers || line is "G90G21G94G17" or "M5S0" or "G0" or "G21" or "$X" or "$H" || line.StartsWith("G92") || Systems.ContainsKey(line) ? ["ok"] : null;
    }

    private void OnCommand(RealtimeCommand command)
    {
        if (command == RealtimeCommand.Hold && !IgnoresHold && !Machine.StartsWith("Door") && Machine != "Alarm") Machine = "Hold:0";
        if (command == RealtimeCommand.Resume && !IgnoresHold) Machine = "Run";
        if (command == RealtimeCommand.Reset)
        {
            (Machine, System, Offset) = ("Idle", "G54", Systems["G54"]);
            OnReset?.Invoke();
        }
        Update();
    }

    /// <summary>Puts the fields into the status.</summary>
    public void Update()
    {
        string Text(Vector3m v) => FormattableString.Invariant($"{v.X:0.0000},{v.Y:0.0000},{v.Z:0.0000}");
        Rig.Controller.Status = $"<{Machine}|MPos:{Text(Position)}|FS:0,0{(ReportsOffset ? "|WCO:" + Text(Offset) : "")}>";
    }

    public void Set(string machine)
    {
        Machine = machine;
        Update();
        Rig.Advance(0.25);
    }

    public static GrblFile File(params string[] lines)
    {
        var file = new GrblFile();
        file.Load(new StringReader(string.Join('\n', lines)), false);
        return file;
    }

    /// <summary>Starts a job and lets it send as much as it can.</summary>
    public void Start(params string[] lines)
    {
        Assert.Empty(Runner.Start(File(lines)));
        Rig.Advance(0.25);
    }

    public JobPhase Phase => Runner.Progress.Phase;
    public string Message => Runner.Progress.Message ?? "";

    /// <summary>The lines since the job started.</summary>
    public string[] Lines => [.. Rig.Controller.Lines.SkipWhile(l => l != "$G").Skip(1).SkipWhile(l => l != "$G")];
    public int Resets => Rig.Controller.Count(RealtimeCommand.Reset);
    public int Holds => Rig.Controller.Count(RealtimeCommand.Hold);
    public int Resumes => Rig.Controller.Count(RealtimeCommand.Resume);

    /// <summary>Waits for the end of a job without moving the clock. After the connection has ended, its last events can come from its own thread.</summary>
    public async Task Ends()
    {
        for (int i = 0; i < 2000 && Runner.Progress.IsActive; i++) await Task.Delay(5);
        Assert.False(Runner.Progress.IsActive, "The job does not end: " + Runner.Progress);
    }

    public void Advance(double seconds) => Rig.Advance(seconds);
    public void Say(params string[] lines) => Rig.Say(lines);
    public void Dispose() => Rig.Dispose();
}
