using System.Collections.Concurrent;
using System.Diagnostics;
using Core.GCode;

namespace Protocol.Tests;

/// <summary>A simulated GRBL with a job runner.</summary>
internal sealed class SimulatedJob : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    public const int StepsPerMillimeter = 250;
    public const int MaxRate = 1500;

    public readonly SimulatedGrblProcess Process;
    public readonly GrblConnection Connection;
    public readonly JobRunner Runner;

    private readonly ConcurrentQueue<string> mTraffic = new();

    private SimulatedJob(SimulatedGrblProcess process)
    {
        Process = process;
        Connection = new GrblConnection(Process, TimeProvider.System);
        Runner = new JobRunner(Connection, TimeProvider.System);
        long start = Stopwatch.GetTimestamp();
        Connection.Traffic += t =>
        {
            mTraffic.Enqueue(FormattableString.Invariant($"{Stopwatch.GetElapsedTime(start).TotalSeconds:0.000} {t.Direction} {t.Text}"));
            if (mTraffic.Count > 80) mTraffic.TryDequeue(out _);
        };
    }

    public static async Task<SimulatedJob> Open(int speed = 1, params string[] lines)
    {
        var job = new SimulatedJob(await SimulatedGrblProcess.Start(speed));
        try
        {
            await job.Connection.ConnectAsync().WaitAsync(Limit);
            foreach (string line in new[] { "$32=1", "$110=1500", "$111=1500", "$120=300", "$121=300" }.Concat(lines))
            {
                if (line.StartsWith('$')) await job.Idle();     //GRBL refuses settings while it moves
                await job.Send(line);
            }
            await job.Idle();
            return job;
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }

    public ControllerState State => Connection.State;
    public JobProgress Progress => Runner.Progress;
    public Vector3m Position => State.MachinePosition!.Value;

    public Task Send(string line) => Connection.SendAsync(line, Limit).IsOk();

    public async Task Until(Func<bool> condition, string what)
    {
        long start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(start) < Limit, $"Not reached: {what}. {Progress} {State}");
            await Task.Delay(5);
        }
    }

    public async Task Idle()
    {
        int count = State.StatusCount + 2;
        await Until(() => State.StatusCount >= count && State is { Machine: MachineState.Idle, MachinePosition: not null, WorkOffset: not null }, "idle");
    }

    public void Start(params string[] lines) => Start(JobRig.File(lines));
    public void Start(GrblFile file) => Assert.Empty(Runner.Start(file));

    public Task Ends() => Until(() => Progress is { Phase: not JobPhase.Idle, IsActive: false }, "end of the job");

    /// <summary>The job has ended in this way and without a message. Otherwise the last traffic shows why.</summary>
    public void HasEnded(JobPhase phase)
    {
        if (Progress.Phase != phase || Progress.Message != null)
            Assert.Fail($"Not {phase} without a message: {Progress}\n{string.Join('\n', mTraffic)}");
    }

    public Task Is(JobPhase phase) => Until(() => Progress.Phase == phase, phase.ToString());

    /// <summary>
    /// Fails if the laser is on while the machine stands still. Left out are 0.1 s for slowing down, and the last 0.03 s: GRBL switches the
    /// laser on with the first segment of a movement, some milliseconds before the first step.
    /// </summary>
    public void LaserIsOffAtRest()
    {
        (double Time, int X, int Y, int Laser)[] rows = Process.Recording();
        for (int start = 0, end; start < rows.Length; start = end)
        {
            for (end = start; end < rows.Length && (rows[end].X, rows[end].Y) == (rows[start].X, rows[start].Y); end++) { }
            for (int i = start; i < end; i++)
                if (rows[i].Time > rows[start].Time + 0.1 && rows[i].Time < rows[end - 1].Time - 0.03)
                    Assert.True(rows[i].Laser == 0, $"Laser {rows[i].Laser} at rest at {rows[i].Time}, from {rows[start].Time} to {rows[end - 1].Time}");
        }
    }

    public void Dispose() => Connection.Dispose();
}

/// <summary>Whole jobs on GRBL's own firmware. Nothing here touches a real port.</summary>
public class SimulatedJobTests
{
    //Each case has its own GRBL. They run at the same time, as many as SimulatedGrblProcess.Room allows
    private static Task Each<T>(IEnumerable<T> cases, Func<T, Task> test) => Task.WhenAll(cases.Select(c => Task.Run(async () =>
    {
        try { await test(c); }
        catch (Exception e) when (e is not OperationCanceledException) { throw new InvalidOperationException($"Case {c}: {e.Message}", e); }
    })));

    private static Task Once(Func<Task> test) => Each([0], _ => test());

    private static void Near(Vector3m expected, Vector3m? actual, decimal tolerance = 0.006m)
    {
        Vector3m difference = actual!.Value - expected;
        Assert.True(Math.Abs(difference.X) <= tolerance && Math.Abs(difference.Y) <= tolerance && Math.Abs(difference.Z) <= tolerance, $"{actual} instead of {expected}");
    }

    private static Vector3m V(decimal x, decimal y = 0, decimal z = 0) => new(x, y, z);

    //0: G0 along X, 1: G1 along Y, 2: a half circle, 3: back in G1
    private static readonly string[] Shape = ["M4 S500", "G0 X30", "G1 Y20 F1200", "G2 X50 Y20 I10 J0", "G1 X50 Y0", .. Enumerable.Range(1, 10).Select(i => $"G1 X{50 - i} Y{i % 2}")];

    private static readonly (string Name, Func<Vector3m, bool> IsThere)[] Places =
    [
        ("G0", p => p.X > 10), ("end of G0", p => p.X > 29.5m), ("G1", p => p.Y > 8), ("G2", p => p.X > 35 && p.Y > 21), ("G1 back", p => p.X > 49.9m && p.Y < 15)
    ];

    [SimulatedFact]
    public Task PauseAndResume() => Each(Places, async place =>
    {
        using SimulatedJob job = await SimulatedJob.Open();
        job.Start(Shape);
        await job.Until(() => place.IsThere(job.Position), place.Name);
        job.Runner.Pause();
        await job.Is(JobPhase.Paused);
        (Vector3m position, Vector3m? offset) = (job.Position, job.State.WorkOffset);
        await Task.Delay(1000);
        Assert.Equal((JobPhase.Paused, MachineState.Hold, position, offset), (job.Progress.Phase, job.State.Machine, job.Position, job.State.WorkOffset));
        Assert.Equal(0, job.State.Power);
        job.Runner.Resume();
        await job.Ends();
        job.HasEnded(JobPhase.Completed);
        Near(V(0), job.Position);
        job.LaserIsOffAtRest();

        //No part of the path is left out: the next recorded position is never further away than the speed allows
        (double Time, int X, int Y, int Laser)[] rows = job.Process.Recording();
        for (int i = 1; i < rows.Length; i++)
        {
            double distance = Math.Sqrt(Math.Pow(rows[i].X - rows[i - 1].X, 2) + Math.Pow(rows[i].Y - rows[i - 1].Y, 2)) / SimulatedJob.StepsPerMillimeter;
            Assert.True(distance <= Math.Sqrt(2) * SimulatedJob.MaxRate / 60 * (rows[i].Time - rows[i - 1].Time) + 0.1, $"Gap of {distance} mm at {rows[i].Time}");
        }
        Assert.InRange(rows.Max(r => r.Y) / (double)SimulatedJob.StepsPerMillimeter, 29.98, 30.01);
    });

    [SimulatedFact]
    public Task StopAndStartAgain() => Each(Places.SelectMany(p => new[] { (p.Name, p.IsThere, Paused: false), (p.Name, p.IsThere, Paused: true) }), async place =>
    {
        using SimulatedJob job = await SimulatedJob.Open(1, "G0 X4 Y3", "G92 X0 Y0 Z0");
        job.Start(Shape);
        await job.Until(() => place.IsThere(job.Position - V(4, 3)), place.Name);
        ControllerState? held = null;
        job.Connection.StateChanged += s => { if (s is { Machine: MachineState.Hold, SubState: 0 }) held = s; };
        if (place.Paused)
        {
            job.Runner.Pause();
            await job.Is(JobPhase.Paused);
        }
        job.Runner.Stop();
        await job.Ends();
        job.HasEnded(JobPhase.Stopped);
        Assert.Equal(held!.MachinePosition, job.Position);
        await job.Idle();
        Near(V(4, 3), job.State.WorkOffset, job.State.PositionTolerance);
        Near(held.WorkPosition!.Value, job.State.WorkPosition, 0.01m);
        Assert.Equal(0, job.State.Power);
        await Task.Delay(2000);                             //none of the waiting moves may run now
        Assert.Equal((held.MachinePosition, MachineState.Idle), (job.Position, job.State.Machine));
        job.LaserIsOffAtRest();

        if (!place.Paused) return;
        job.Start(Shape);
        await job.Ends();
        Assert.Equal(JobPhase.Completed, job.Progress.Phase);
        Near(V(4, 3), job.Position);
    });

    private static readonly (string Name, string[] Lines)[] Origins =
    [
        ("G92", ["G92 X0 Y0 Z0"]), ("G10", ["G10 L2 P1 X10 Y10 Z0"]), ("both", ["G10 L2 P1 X3 Y4 Z0", "G92 X0 Y0 Z0"]), ("G55", ["G10 L2 P2 X10 Y10 Z0", "G55"])
    ];

    [SimulatedFact]
    public Task EveryKindOfOrigin() => Each(Origins.SelectMany(o => new[] { (o.Name, o.Lines, Unit: "$13=0"), (o.Name, o.Lines, Unit: "$13=1") }), async origin =>
    {
        using SimulatedJob job = await SimulatedJob.Open(1, ["G0 X10 Y10", origin.Unit, .. origin.Lines]);
        Near(V(10, 10), job.State.WorkOffset);
        await job.Send("$#");
        var stored = job.State.Offsets.Where(o => o.Key.StartsWith("G5")).ToDictionary();
        job.Start(Shape);
        await job.Until(() => job.State.WorkPosition is { Y: > 5 }, "G1");
        job.Runner.Stop();
        await job.Ends();
        job.HasEnded(JobPhase.Stopped);
        Near(V(10, 10), job.State.WorkOffset, job.State.PositionTolerance);
        await job.Idle();
        await job.Send("$#");
        await job.Send("$G");
        Assert.Equal(stored, job.State.Offsets.Where(o => o.Key.StartsWith("G5")).ToDictionary());
        Assert.Equal(origin.Name == "G55" ? "G55" : "G54", job.State.CoordinateSystem);
    });

    [SimulatedFact]
    public Task TheFileChangesTheOrigin() => Each(["G92 X5 Y5", "G55", "G10 L2 P1 X20 Y0"], async line =>
    {
        using SimulatedJob job = await SimulatedJob.Open(1, "G0 X10 Y10", "G92 X0 Y0 Z0", "G10 L2 P2 X1 Y1 Z0");
        job.Start(["M4 S500", "G1 X1 F1200", line, .. Enumerable.Range(1, 20).Select(i => $"G1 X{i * 5 % 40} Y{i}")]);
        await job.Until(() => job.State.WorkOffset is { } o && o != V(10, 10), "the change");
        await Task.Delay(300);
        job.Runner.Stop();
        await job.Ends();
        Near(V(10, 10), job.State.WorkOffset, job.State.PositionTolerance);
        Assert.Equal((JobPhase.Stopped, line.StartsWith("G10")), (job.Progress.Phase, job.Progress.Message?.Contains("G10") == true));
        await job.Send("$G");
        Assert.Equal("G54", job.State.CoordinateSystem);
    });

    [SimulatedFact]
    public Task StopThreeTimes() => Once(async () =>
    {
        using SimulatedJob job = await SimulatedJob.Open(1, "G0 X4.321 Y3.217", "G92 X0 Y0 Z0");
        Vector3m origin = job.State.WorkOffset!.Value;
        var differences = new List<Vector3m>();
        for (int i = 0; i < 3; i++)
        {
            job.Start(Shape);
            await job.Until(() => job.State.WorkPosition is { Y: > 3 }, "G1");
            job.Runner.Stop();
            await job.Ends();
            job.HasEnded(JobPhase.Stopped);
            await job.Idle();
            differences.Add(job.State.WorkOffset!.Value - origin);
            await job.Send("G0 X0 Y0");
            await job.Idle();
        }
        Assert.All(differences, d => Near(V(0), d, 0.001m));
    });

    [SimulatedFact]
    public Task ResetDuringAMovement() => Each(["job", "jog"], async what =>
    {
        using SimulatedJob job = await SimulatedJob.Open(1, "G10 L2 P1 X2 Y2 Z0", "G0 X5 Y5", "G92 X0 Y0 Z0");
        Vector3m origin = job.State.WorkOffset!.Value;
        var sent = new List<string>();
        if (what == "job") job.Start(Shape);
        else await job.Send("$J=G91 G21 X100 F1000");
        await job.Until(() => job.Position.X > 15, "the movement");
        job.Connection.Traffic += t => { if (t.Direction == TrafficDirection.Sent) sent.Add(t.Text); };
        job.Runner.Reset();
        await job.Until(() => job.State.Machine == MachineState.Alarm && !job.Progress.IsActive && job.Progress.Message != null, "the alarm");
        await Task.Delay(700);
        Assert.Empty(sent);
        Assert.Equal(what == "job" ? JobPhase.Failed : JobPhase.Idle, job.Progress.Phase);
        Assert.Contains("restored after unlocking", job.Progress.Message);

        await job.Send("$X");
        await job.Until(() => job.Progress.Message!.Contains("was restored"), "the origin");
        Assert.Equal(["$X", "G21"], sent[..2]);
        Near(origin, job.State.WorkOffset, job.State.PositionTolerance);
        Assert.True(job.State.PositionDoubtful);
        await job.Send("$#");
        Assert.Equal(V(2, 2), job.State.Offsets["G54"]);
        job.LaserIsOffAtRest();
    });

    [SimulatedFact]
    public Task ResetWhileIdle() => Once(async () =>
    {
        using SimulatedJob job = await SimulatedJob.Open(1, "G0 X5 Y5", "G92 X0 Y0 Z0");
        int restarts = job.State.Restarts;
        job.Runner.Reset();
        await job.Until(() => job.State.Restarts > restarts && !job.Progress.IsActive, "the reset");
        Near(V(5, 5), job.State.WorkOffset, job.State.PositionTolerance);
        Assert.Equal((JobPhase.Idle, null, false), (job.Progress.Phase, job.Progress.Message, job.State.PositionDoubtful));
    });

    [SimulatedFact]
    public Task FailuresAndPausesOfTheFile() => Each(["G41", "M0", "ends", "$32=0", "G55 at the start"], async what =>
    {
        using SimulatedJob job = await SimulatedJob.Open();
        switch (what)
        {
            case "G41":
                GrblFile file = JobRig.File("G1 X10 F600", "G4 P0", "G1 X20");
                file.Commands[1] = new GrblCommand("G41");  //after the check, as if the check had missed it
                job.Start(file);
                await job.Ends();
                Assert.Equal((JobPhase.Failed, 2), (job.Progress.Phase, job.Progress.FailedLine));
                Assert.Contains("error 20", job.Progress.Message);
                break;
            case "M0":
                job.Start("M4 S500", "G1 X5 F1200", "M0", "G1 X10");
                await job.Is(JobPhase.Paused);
                Assert.Contains("has a pause", job.Progress.Message);
                Near(V(5), job.Position);
                job.Runner.Resume();
                await job.Ends();
                job.HasEnded(JobPhase.Completed);
                break;
            case "ends":
                job.Start(Shape);
                await job.Until(() => job.Position.X > 5, "G0");
                job.Process.Kill();
                long start = Stopwatch.GetTimestamp();
                await job.Ends();
                Assert.Equal(JobPhase.Failed, job.Progress.Phase);
                Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 1);
                break;
            case "$32=0":
                await job.Send("$32=0");
                Assert.Contains("Laser mode is off", Assert.Single(job.Runner.Start(JobRig.File(Shape))).Message);
                break;
            default:
                await job.Send("G10 L2 P2 X3 Y3");
                await job.Send("G55");
                job.Start("M4 S500", "G1 X5 F1200", "M2");
                await job.Ends();
                Assert.Equal(JobPhase.Completed, job.Progress.Phase);
                Near(V(3, 3), job.Position);
                break;
        }
    });
}

/// <summary>The simulator carries out about 30 lines per second, so this takes more than a minute. It has its own class so that it runs beside the others.</summary>
public class SampleFileTests
{
    [SimulatedFact]
    public async Task Completes()
    {
        using SimulatedJob job = await SimulatedJob.Open(20, "$110=5000", "$111=5000", "$120=2000", "$121=2000");
        string folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "sample_gcode"))) folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar))!;
        var file = new GrblFile();
        file.LoadFile(Path.Combine(folder, "sample_gcode", "sailfish_point.nc"), false);
        var errors = new List<string>();
        job.Connection.Traffic += t => { if (t.Note != TrafficNote.None || t.Text.StartsWith("error")) errors.Add(t.Text); };
        job.Start(file);
        long start = Stopwatch.GetTimestamp();
        while (job.Progress.IsActive && Stopwatch.GetElapsedTime(start) < TimeSpan.FromMinutes(10)) await Task.Delay(50);
        job.HasEnded(JobPhase.Completed);
        Assert.Equal((file.Count, file.Count), (job.Progress.Sent, job.Progress.Answered));
        Assert.Empty(errors);
        await job.Idle();
        Assert.Equal((0m, 0m), (Math.Round(job.Position.X, 2), Math.Round(job.Position.Y, 2)));
        Assert.Equal(0, job.State.Power);
        (double Time, int X, int Y, int Laser)[] rows = job.Process.Recording();
        Assert.Equal(0, rows[^1].Laser);
        Assert.InRange(rows.Max(r => r.X), 10.7 * SimulatedJob.StepsPerMillimeter, 10.9 * SimulatedJob.StepsPerMillimeter);
        Assert.InRange(rows.Max(r => r.Laser), 100, 130);
    }
}
