using System.Text;
using Core.GCode;

namespace Protocol.Tests;

/// <summary>The job against a scripted controller.</summary>
public class JobRunnerTests
{
    private static readonly string[] Five = ["G1 X1 F600", "X2", "X3", "X4", "X5"];
    private static readonly string[] Footer = ["M5", "G90G21", "G0X0Y0", "G4P0.01"];

    private static Vector3m V(decimal x, decimal y = 0, decimal z = 0) => new(x, y, z);

    //---------- Without incidents ----------

    [Fact]
    public async Task SendsExactly()
    {
        using JobRig job = await JobRig.Create();
        int before = job.Rig.Controller.Bytes.Count;
        job.Start("G1 X1 F600", "(note)", "%", "G1 X2");
        job.Advance(1);
        string sent = Encoding.ASCII.GetString([.. job.Rig.Controller.Bytes.Skip(before).Where(b => b != '?')]);
        Assert.Equal("$G\nG90G21G94G17\nM5S0\nG0\nG1X1F600\nG1X2\nM5\nG90G21\nG0X0Y0\nG4P0.01\n", sent);
        Assert.Equal(new JobProgress(JobPhase.Completed, 4, 4, 4, job.Runner.Progress.Elapsed, null, null, null), job.Runner.Progress);
        Assert.Equal([JobPhase.Running, JobPhase.Finishing, JobPhase.Completed], job.Progress.Select(p => p.Phase).Distinct());
        Assert.NotNull(job.Rig.Connection.TryBeginJob());
    }

    [Theory]
    [InlineData("G54", "G1 X1 F600", "G90G21")]
    [InlineData("G55", "G1 X1 F600", "G90G21")]
    [InlineData("G55", "M30", "G90G21G55")]
    [InlineData("G54", "G55", "G90G21G54")]
    [InlineData("G54", "M2", "G90G21")]
    public async Task EndsAtTheOriginOfTheStart(string system, string line, string expected)
    {
        using JobRig job = await JobRig.Create(system: system);
        job.Start(line);
        job.Advance(1);
        Assert.Equal(JobPhase.Completed, job.Phase);
        Assert.Equal(expected, job.Lines[^3]);
    }

    [Fact]
    public async Task CompletedOnlyWhenIdleAfterTheLastAnswer()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start("G1 X1 F600");
        Assert.Equal(JobPhase.Finishing, job.Phase);
        job.Machine = "Run";
        job.Update();
        job.Say("ok", "ok", "ok", "ok", "ok");
        job.Advance(1);
        Assert.Equal(JobPhase.Finishing, job.Phase);
        job.Set("Idle");
        Assert.Equal(JobPhase.Completed, job.Phase);
    }

    [Fact]
    public async Task IdleBeforeTheLastAnswerIsNotTheEnd()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start("G1 X1 F600");
        job.Say("ok", "ok", "ok", "ok");
        job.Advance(3);
        Assert.Equal(JobPhase.Finishing, job.Phase);
    }

    [Fact]
    public async Task KeepsTheBufferFull()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start([.. Enumerable.Range(0, 300).Select(i => $"G1 X{i % 50}.125 Y{i % 7} F600")]);
        job.Machine = "Run";
        while (job.Phase is JobPhase.Running or JobPhase.Finishing && job.Lines.Length < 305) job.Say("ok");
        Assert.InRange(job.Rig.Controller.MostUnanswered, 100, 127);
    }

    [Theory]
    [InlineData("G10 L2 P1 X0"), InlineData("G28.1"), InlineData("G10 L20 P1 X0 Y0")]
    public async Task NothingFollowsALineThatStores(string line)
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start("G0 X1", line, "G0 X2");
        Assert.Equal(line.Replace(" ", ""), job.Lines[^1]);
        job.Say("ok");
        Assert.Equal(line.Replace(" ", ""), job.Lines[^1]);
        job.Say("ok");
        Assert.Contains("G0X2", job.Lines);
    }

    [Fact]
    public async Task NoTimeLimitWhileStatusesCome()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.Set("Run");
        job.Advance(1800);
        Assert.Equal(JobPhase.Finishing, job.Phase);        //all lines fit, but none is answered
    }

    [Fact]
    public async Task StartIsRefused()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        Assert.True(Assert.Single(job.Runner.Start(JobRig.File("G41", "G0 X1"))).Blocks);
        Task<CommandResult> command = job.Rig.Send("G0 X1");
        Assert.Contains("command is not finished", Assert.Single(job.Runner.Start(JobRig.File("G0 X1"))).Message);
        job.Say("ok");
        await command.IsOk();
        job.Start(Five);
        Assert.Contains("Another job", Assert.Single(job.Runner.Start(JobRig.File("G0 X1"))).Message);
        await job.Rig.Send("G0 X1").Is(CommandOutcome.NotSent, CommandFailure.JobActive);
    }

    [Fact]
    public async Task RemainingTime()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start("G1 X10 F60", "X20", "X30", "X40");       //10 s each
        job.Set("Run");
        Assert.Null(job.Runner.Progress.Remaining);
        job.Say("ok");
        job.Advance(5);
        Assert.Null(job.Runner.Progress.Remaining);
        job.Advance(14.5);
        Assert.Equal(20, job.Runner.Progress.Elapsed.TotalSeconds, 0);
        Assert.Equal(60, job.Runner.Progress.Remaining!.Value.TotalSeconds, 0);
        job.Runner.Pause();
        job.Advance(100);
        Assert.Equal(JobPhase.Paused, job.Phase);
        Assert.Equal(20, job.Runner.Progress.Elapsed.TotalSeconds, 0);
    }

    //---------- Pause and resume ----------

    [Fact]
    public async Task PauseAndResume()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start([.. Enumerable.Repeat("G1 X1.125 Y1.125 F600", 20)]);
        job.Machine = "Run";
        int lines = job.Lines.Length;
        job.Runner.Pause();
        Assert.Equal(JobPhase.Pausing, job.Phase);
        job.Say("ok", "ok");                                //they are counted, but nothing follows
        Assert.Equal(lines, job.Lines.Length);
        Assert.Equal(2, job.Runner.Progress.Answered);
        job.Advance(0.3);
        Assert.Equal(JobPhase.Paused, job.Phase);
        job.Say("ok");
        Assert.Equal((lines, 1, 0), (job.Lines.Length, job.Holds, job.Resumes));
        job.Runner.Resume();
        job.Runner.Resume();
        Assert.Equal(JobPhase.Resuming, job.Phase);
        job.Advance(0.3);
        Assert.Equal((JobPhase.Running, 1), (job.Phase, job.Resumes));
        Assert.Equal(lines + 3, job.Lines.Length);
    }

    [Theory]
    [InlineData("Hold:1"), InlineData("Door:1"), InlineData("Door:2")]
    public async Task ResumeMustWait(string state)
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.Set(state);
        Assert.Equal(JobPhase.Paused, job.Phase);
        Assert.Contains(state.StartsWith("Door") ? "door" : "pause", job.Message);
        job.Runner.Resume();
        Assert.Equal((JobPhase.Paused, 0), (job.Phase, job.Resumes));
        job.Set(state[..^1] + "0");
        job.Runner.Resume();
        Assert.Equal((JobPhase.Resuming, 1), (job.Phase, job.Resumes));
    }

    [Fact]
    public async Task APauseThatIsNotConfirmedStopsTheJob()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.IgnoresHold = true;
        job.Set("Run");
        job.Runner.Pause();
        job.Advance(9.8);
        Assert.Equal((JobPhase.Pausing, 0), (job.Phase, job.Resets));
        job.Advance(5);
        Assert.Equal((JobPhase.Failed, 1), (job.Phase, job.Resets));
        Assert.Contains("did not confirm the pause", job.Message);
        Assert.True(job.Rig.State.PositionDoubtful);
    }

    [Fact]
    public async Task ALostResumeGoesBackToPaused()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.Runner.Pause();
        job.Advance(0.5);
        job.IgnoresHold = true;
        job.Runner.Resume();
        job.Advance(3);
        Assert.Equal((JobPhase.Paused, 1), (job.Phase, job.Resumes));
        Assert.Contains("still paused", job.Message);
    }

    [Fact]
    public async Task AButtonOfTheMachineResumes()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.Set("Hold:0");
        Assert.Equal(JobPhase.Paused, job.Phase);
        job.Set("Run");
        Assert.Contains(job.Phase, new[] { JobPhase.Running, JobPhase.Finishing });
        Assert.Equal(0, job.Resumes);
    }

    [Fact]
    public async Task AnOldStatusDoesNotConfirmAPause()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.Runner.Pause();
        job.Advance(0.5);
        job.IgnoresHold = true;
        job.Runner.Resume();
        job.Runner.Pause();
        job.Say("<Hold:0|MPos:0,0,0|FS:0,0>");
        Assert.Equal(JobPhase.Pausing, job.Phase);
        job.Advance(0.5);
        Assert.Equal(JobPhase.Paused, job.Phase);
    }

    //---------- Stop ----------

    private static void Enter(JobRig job, JobPhase phase)
    {
        job.Start(phase == JobPhase.Finishing ? ["G1 X1 F600"] : [.. Enumerable.Repeat("G1 X1.125 Y1.125 F600", 20)]);
        job.Machine = "Run";
        job.Update();
        if (phase is JobPhase.Pausing or JobPhase.Paused or JobPhase.Resuming) job.Runner.Pause();
        if (phase is JobPhase.Paused or JobPhase.Resuming) job.Advance(0.5);
        if (phase == JobPhase.Resuming) job.Runner.Resume();
        Assert.Equal(phase, job.Phase);
    }

    public static TheoryData<JobPhase> ActivePhases => [JobPhase.Running, JobPhase.Pausing, JobPhase.Paused, JobPhase.Resuming, JobPhase.Finishing];

    [Theory, MemberData(nameof(ActivePhases))]
    public async Task StopFromEveryPhase(JobPhase phase)
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30, 5); j.Offset = V(10, 5, 1); });
        Enter(job, phase);
        int lines = job.Lines.Length, realtime = job.Rig.Controller.Realtime.Count;
        job.Runner.Stop();
        Assert.Equal((byte)'!', job.Rig.Controller.Realtime[realtime]);
        job.Advance(5);
        Assert.Equal((JobPhase.Stopped, 1, ""), (job.Phase, job.Resets, job.Message));
        Assert.Equal(["G21", "G92X20.000Y0.000Z-1.000"], job.Lines[lines..]);
        Assert.Equal(V(10, 5, 1), job.Rig.State.WorkOffset);
        Assert.False(job.Rig.State.PositionDoubtful);
        Assert.Null(job.Runner.Progress.FailedLine);
        job.Start("G0 X1");
    }

    [Fact]
    public async Task OriginInInches()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(1.1811m); j.Offset = V(0.3937m); }, inches: true);
        job.Start(Five);
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal("G92X20.000Y0.000Z0.000", job.Lines[^1]);
        Assert.Equal((JobPhase.Stopped, ""), (job.Phase, job.Message));
    }

    [Theory]
    [InlineData(0, false), InlineData(3, true)]
    public async Task OriginInAnotherSystem(int g92, bool expected)
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Systems["G55"] = V(50); j.Offset = V(50 + g92); j.Position = V(60); }, system: "G55");
        job.Start(Five);
        int lines = job.Lines.Length;
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal(expected ? ["G55", "G21", $"G92X{10 - g92}.000Y0.000Z0.000"] : ["G55"], job.Lines[lines..]);
        Assert.Equal((JobPhase.Stopped, ""), (job.Phase, job.Message));
    }

    [Fact]
    public async Task NothingIsSentIfTheOriginIsUnchanged()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Systems["G54"] = j.Offset = V(7); });
        job.Start(Five);
        int lines = job.Lines.Length;
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal((JobPhase.Stopped, lines), (job.Phase, job.Lines.Length));
    }

    [Fact]
    public async Task TheOriginSetJustBeforeTheStartCounts()
    {
        using JobRig job = await JobRig.Create(j => { j.Position = V(30); j.Answers = false; });
        await job.Rig.Send("G92X0Y0Z0").IsOk();             //no status since then
        job.Start(Five);
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal("G92X0.000Y0.000Z0.000", job.Lines[^1]);
    }

    [Fact]
    public async Task StopTwiceDoesNotWait()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.IgnoresHold = true;
        job.Set("Run");
        job.Runner.Stop();
        job.Advance(0.3);
        Assert.Equal(0, job.Resets);
        job.Runner.Stop();
        Assert.Equal(1, job.Resets);
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal((JobPhase.Stopped, 1, 1), (job.Phase, job.Resets, job.Holds));
        Assert.True(job.Rig.State.PositionDoubtful);
    }

    [Fact]
    public async Task StopWithoutHoldOrStatus()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Offset = V(4); });
        job.Start(Five);
        job.IgnoresHold = true;
        job.Set("Run");
        job.Runner.Stop();
        job.Advance(1.9);
        Assert.Equal(0, job.Resets);
        job.Advance(3);
        Assert.Equal((JobPhase.Stopped, 1), (job.Phase, job.Resets));
        Assert.Contains("restored, but the position may be wrong", job.Message);
        Assert.Equal(V(4), job.Rig.State.WorkOffset);

        job.Start(Five);
        job.Rig.Controller.OnCommand = null;
        job.Rig.Controller.Status = null;
        job.Runner.Stop();
        job.Advance(0.6);
        Assert.Equal(2, job.Resets);
    }

    [Fact]
    public async Task StopWhenTheControllerNeverAnswers()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        int lines = job.Lines.Length;
        job.Rig.Controller.AnswersReset = false;
        job.Runner.Stop();
        job.Advance(7);
        Assert.Equal((JobPhase.Failed, lines), (job.Phase, job.Lines.Length));
        Assert.Contains("Switch off the laser at the machine", job.Message);
        Assert.True(job.Rig.State.PositionDoubtful);
    }

    [Fact]
    public async Task APositionThatChangedIsDoubtful()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        job.Start(Five);
        job.OnReset = () => job.Position = V(30.002m);
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal("G92X20.002Y0.000Z0.000", job.Lines[^1]);
        Assert.True(job.Rig.State.PositionDoubtful);
        Assert.Contains("may be wrong", job.Message);
        Assert.Contains(JobCheck.Check(JobRig.File(Five), job.Rig.State), i => i is { Blocks: false } && i.Message.Contains("since the last stop"));
    }

    [Theory]
    [InlineData("$X", true), InlineData("$H", false)]
    public async Task AfterAnAlarmTheUserDecides(string line, bool doubtful)
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        job.Start(Five);
        job.IgnoresHold = true;
        job.Set("Run");
        int lines = job.Lines.Length;
        job.OnReset = () => { job.Machine = "Alarm"; job.Rig.Controller.Say("ALARM:3"); };
        job.Runner.Reset();
        job.Advance(20);
        Assert.Equal((JobPhase.Failed, lines), (job.Phase, job.Lines.Length));
        Assert.Contains("restored after unlocking or homing", job.Message);

        job.Answers = true;
        Task<CommandResult> command = job.Rig.Send(line);
        job.Set("Idle");
        await command.IsOk();
        job.Advance(1);
        Assert.Equal([line, "G21", "G92X20.000Y0.000Z0.000"], job.Lines[lines..]);
        Assert.Equal(doubtful, job.Rig.State.PositionDoubtful);
        Assert.Equal(doubtful, job.Message.Contains("may be wrong"));
        Assert.Equal(V(10), job.Rig.State.WorkOffset);

        await job.Rig.Send("G92 X0 Y0").IsOk();
        Assert.False(job.Rig.State.PositionDoubtful);
    }

    [Fact]
    public async Task OnlyTheUserEndsTheDoubt()
    {
        using JobRig job = await JobRig.Create();
        job.Rig.Connection.MarkPositionDoubtful();
        foreach (string line in new[] { "$X", "G92 X0", "G92.1", "G10 L2 P1 X0 Y0", "G0 X1 Y1" })
        {
            await job.Rig.Send(line).IsOk();
            Assert.True(job.Rig.State.PositionDoubtful, line);
        }
        job.Start("G92 X0 Y0");
        job.Advance(1);
        Assert.Equal(JobPhase.Completed, job.Phase);
        Assert.True(job.Rig.State.PositionDoubtful);
        await job.Rig.Send("G10 L20 P1 X0 Y0").IsOk();
        Assert.False(job.Rig.State.PositionDoubtful);
    }

    [Theory]
    [InlineData("error"), InlineData("wrong"), InlineData("no offset"), InlineData("silent")]
    public async Task TheOriginCannotBeRestored(string how)
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        job.Start(Five);
        Func<string, string[]?> usual = job.Rig.Controller.Answer;
        if (how == "no offset") job.OnReset = () => job.ReportsOffset = false;
        else job.Rig.Controller.Answer = l => !l.StartsWith("G92") ? usual(l) : how == "error" ? ["error:9"] : how == "wrong" ? ["ok"] : null;
        job.Runner.Stop();
        job.Advance(15);
        Assert.Equal(JobPhase.Stopped, job.Phase);
        Assert.Contains("The origin could not be restored", job.Message);
        Assert.Equal(how == "no offset", !job.Lines.Any(l => l.StartsWith("G92")));
    }

    [Fact]
    public async Task WaitsForTheOffsetAfterTheReset()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        job.Start(Five);
        job.OnReset = () => job.ReportsOffset = false;
        job.Runner.Stop();
        job.Advance(1);
        Assert.Equal(JobPhase.Stopping, job.Phase);
        job.ReportsOffset = true;
        job.Update();
        job.Advance(1);
        Assert.Equal((JobPhase.Stopped, ""), (job.Phase, job.Message));
        Assert.Equal(V(10), job.Rig.State.WorkOffset);
    }

    [Fact]
    public async Task ResetWithoutAJob()
    {
        using JobRig job = await JobRig.Create(j => { j.Position = V(30); j.Offset = V(10); });
        job.Runner.Reset();
        job.Advance(2);
        Assert.Equal((JobPhase.Idle, V(10), ""), (job.Phase, job.Rig.State.WorkOffset, job.Message));
        Assert.False(job.Rig.State.PositionDoubtful);
        Assert.Equal((1, 0), (job.Resets, job.Holds));
    }

    [Fact]
    public async Task AStoredOriginIsMentioned()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start("G10 L2 P1 X5", "G1 X1 F600");
        job.Say("ok");
        job.Runner.Stop();
        job.Advance(3);
        Assert.Equal(JobPhase.Stopped, job.Phase);
        Assert.Contains("stored origin with G10", job.Message);
    }

    [Fact]
    public async Task ANewOriginReplacesTheOneToRestore()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        job.Start(Five);
        job.Machine = "Alarm";
        job.Update();
        job.Say("ALARM:1");
        job.OnReset = () => job.ReportsOffset = false;
        job.Runner.Reset();
        job.Advance(0.1);
        job.Answers = true;
        job.Advance(10);
        Assert.Contains("could not be restored", job.Message);

        //The same, but the machine must be unlocked first and does not say its offset
        job.ReportsOffset = true;
        job.Offset = V(10);
        job.Update();
        job.Advance(1);
        job.OnReset = () => { job.ReportsOffset = false; job.Machine = "Alarm"; };
        job.Runner.Reset();
        job.Advance(5);
        Assert.Contains("restored after unlocking", job.Message);
        job.Set("Idle");
        Assert.Contains("not restored yet", Assert.Single(job.Runner.Start(JobRig.File(Five))).Message);
        int lines = job.Lines.Length;
        await job.Rig.Send("G92 X1 Y1 Z0").IsOk();
        job.ReportsOffset = true;
        job.Update();
        job.Advance(1);
        Assert.Equal(lines + 1, job.Lines.Length);
        Assert.DoesNotContain("restored", job.Message);
        Assert.False(job.Rig.State.PositionDoubtful);
        job.Start(Five);
    }

    //---------- Failures ----------

    [Theory, MemberData(nameof(ActivePhases))]
    public async Task ErrorInEveryPhase(JobPhase phase)
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        Enter(job, phase);
        int lines = job.Lines.Length;
        job.Say("error:20");
        job.Advance(5);
        Assert.Equal((JobPhase.Failed, 1, 1), (job.Phase, job.Runner.Progress.FailedLine, job.Resets));
        Assert.Contains("Line 1 (G1 X1", job.Message);
        Assert.Contains("error 20", job.Message);
        Assert.Equal(lines, job.Lines.Length);
    }

    [Fact]
    public async Task TheErrorNamesItsLine()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(["", .. Five]);
        job.Set("Run");
        job.Say("ok", "ok", "error:20", "ok", "error:9");
        job.Advance(3);
        Assert.Equal((JobPhase.Failed, 4), (job.Phase, job.Runner.Progress.FailedLine));
        Assert.Contains("Line 4 (X3) was refused", job.Message);
        Assert.Contains("Up to 6 lines after it", job.Message);
    }

    [Theory, MemberData(nameof(ActivePhases))]
    public async Task AlarmInEveryPhase(JobPhase phase)
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        Enter(job, phase);
        int lines = job.Lines.Length, realtime = Commands(job);
        job.Machine = "Alarm";
        job.Update();
        job.Say("ALARM:1");
        job.Advance(20);
        Assert.Equal((JobPhase.Failed, 1, lines, realtime), (job.Phase, job.Runner.Progress.FailedLine, job.Lines.Length, Commands(job)));
        Assert.Contains("alarm 1", job.Message);
        Assert.True(job.Rig.State.PositionDoubtful);
    }

    private static int Commands(JobRig job) => job.Rig.Controller.Realtime.Count(b => b != '?');

    [Fact]
    public async Task TheOriginSurvivesAnAlarmAndTheResetAfterIt()
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        job.Start(Five);
        job.Machine = "Alarm";
        job.Update();
        job.Say("ALARM:1");
        job.OnReset = () => job.Machine = "Alarm";
        job.Runner.Reset();
        job.Advance(1);
        Assert.Equal(JobPhase.Failed, job.Phase);
        Assert.Contains("alarm 1", job.Message);
        job.Set("Idle");                                    //unlocked
        job.Advance(1);
        Assert.Equal("G92X20.000Y0.000Z0.000", job.Lines[^1]);
        Assert.True(job.Rig.State.PositionDoubtful);
    }

    [Theory, MemberData(nameof(ActivePhases))]
    public async Task RestartInEveryPhase(JobPhase phase)
    {
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Offset = V(3); });
        Enter(job, phase);
        int realtime = Commands(job), lines = job.Rig.Controller.UserLines.Length;
        job.Machine = "Idle";
        job.Offset = V(0);
        job.Update();
        job.Say("", ScriptedController.Grbl11);
        job.Advance(5);
        Assert.Equal((JobPhase.Failed, 1, lines, realtime), (job.Phase, job.Runner.Progress.FailedLine, job.Rig.Controller.UserLines.Length, Commands(job)));
        Assert.Contains("restarted", job.Message);
        Assert.Contains("could not be restored", job.Message);
    }

    [Theory, MemberData(nameof(ActivePhases))]
    public async Task SilenceInEveryPhase(JobPhase phase)
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        Enter(job, phase);
        int lines = job.Lines.Length, holds = job.Holds;
        job.Rig.Controller.OnCommand = null;
        job.Rig.Controller.Status = null;
        job.Rig.Controller.AnswersReset = false;
        job.Advance(20);
        Assert.Equal((JobPhase.Failed, 1, lines), (job.Phase, job.Runner.Progress.FailedLine, job.Lines.Length));
        Assert.Equal((holds + 1, 1), (job.Holds, job.Resets));
        Assert.Contains("Switch off the laser", job.Message);
    }

    [Theory, MemberData(nameof(ActivePhases))]
    public async Task LostConnectionInEveryPhase(JobPhase phase)
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        Enter(job, phase);
        int bytes = job.Rig.Controller.Bytes.Count;
        job.Rig.Controller.BreakReading();
        await job.Ends();
        Assert.Equal((JobPhase.Failed, 1, bytes), (job.Phase, job.Runner.Progress.FailedLine, job.Rig.Controller.Bytes.Count));
        Assert.Contains("may still finish moves", job.Message);
        Assert.Contains("lines after it", job.Message);
    }

    [Fact]
    public async Task LostConnectionWhileStopping()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start(Five);
        job.Rig.Controller.AnswersReset = false;
        job.Runner.Stop();
        job.Rig.Connection.Dispose();
        await job.Ends();
        Assert.Equal(JobPhase.Failed, job.Phase);
    }

    [Fact]
    public async Task MoreAnswersThanLines()
    {
        using JobRig job = await JobRig.Create(j => j.Answers = false);
        job.Start("G1 X1 F600");
        job.Machine = "Run";
        job.Update();
        job.Say("ok", "ok", "ok", "ok", "ok", "ok");
        job.Advance(3);
        Assert.Equal((JobPhase.Failed, 1), (job.Phase, job.Resets));
        Assert.Contains("more answers", job.Message);
    }

    [Fact]
    public async Task ALineThatGotPastTheChecks()
    {
        using JobRig job = await JobRig.Create();
        GrblFile file = JobRig.File("G1 X1 F600", "G1 X2", "G1 X3");
        file.Commands[1] = new GrblCommand("G1 X2 !");
        Assert.Empty(job.Runner.Start(file));
        job.Advance(3);
        Assert.Equal((JobPhase.Failed, 2), (job.Phase, job.Runner.Progress.FailedLine));
        Assert.DoesNotContain(job.Lines, l => l.Contains("X2") || l.Contains("X3"));
    }

    //---------- Random ----------

    [Fact]
    public async Task RandomSequences()
    {
        const int Groups = 8, PerGroup = 1250;
        await SimulatedGrblProcess.Room.WaitAsync();
        try
        {
            await Task.WhenAll(Enumerable.Range(0, Groups).Select(g => Task.Run(async () =>
            {
                for (int i = 0; i < PerGroup; i++) await RandomSequence(g * PerGroup + i);
            })));
        }
        finally { SimulatedGrblProcess.Room.Release(); }
    }

    private static async Task RandomSequence(int seed)
    {
        var random = new Random(seed);
        using JobRig job = await JobRig.Create(j => { j.Answers = false; j.Position = V(30); j.Offset = V(10); });
        Rig rig = job.Rig;
        int resumes = 0, atStop = -1;
        bool lost = false;
        job.Runner.ProgressChanged += p =>
        {
            if (p.Phase == JobPhase.Stopping && atStop < 0) atStop = Files();
            if (p.Phase != JobPhase.Stopping && p.IsActive) atStop = -1;
        };
        int Files() => rig.Controller.Lines.Count(l => l.StartsWith("G1X") || l is "M5" or "G0X0Y0" or "G4P0.01");

        job.Start([.. Enumerable.Range(0, random.Next(1, 40)).Select(i => $"G1 X{i}.5 F600")]);
        for (int step = 0; step < 30 && !lost; step++)
        {
            switch (random.Next(24))
            {
                case < 9: job.Say([.. Enumerable.Repeat("ok", random.Next(1, 6))]); break;
                case < 12: job.Advance(random.NextDouble()); break;
                case 12: job.Runner.Pause(); break;
                case 13 or 14: resumes++; job.Runner.Resume(); break;
                case 15: if (random.Next(3) == 0) job.Runner.Stop(); break;
                case 16: if (random.Next(5) == 0) job.Runner.Reset(); break;
                case 17: if (random.Next(5) == 0) job.Say("error:" + random.Next(1, 38)); break;
                case 18: if (random.Next(5) == 0) { job.Machine = "Alarm"; job.Update(); job.Say("ALARM:" + random.Next(1, 10)); } break;
                case 19: if (random.Next(8) == 0) { job.Offset = V(0); job.Update(); job.Say(ScriptedController.Grbl11); } break;
                case 20: job.Set(new[] { "Run", "Idle", "Hold:0", "Hold:1", "Door:0", "Door:1", "Door:2" }[random.Next(7)]); break;
                case 21: job.IgnoresHold = random.Next(4) == 0; break;
                case 22: if (random.Next(5) == 0) job.OnReset = () => { job.Machine = "Alarm"; rig.Controller.Say("ALARM:3"); }; break;
                case 23:
                    if (random.Next(15) != 0) break;
                    lost = true;
                    rig.Connection.Dispose();
                    break;
            }
            if (!job.Runner.Progress.IsActive) break;
        }

        //It must end, whatever the controller does now
        if (lost) await job.Ends();
        else
        {
            if (random.Next(4) == 0) rig.Controller.AnswersReset = false;
            job.Runner.Stop();
            job.Advance(40);
        }
        string name = $"seed {seed}: {job.Runner.Progress}";
        Assert.False(job.Runner.Progress.IsActive, name);
        Assert.NotEqual(JobPhase.Idle, job.Phase);
        Assert.True(rig.Controller.MostUnanswered <= 127, name);
        Assert.True(job.Resumes <= resumes, name);
        if (atStop >= 0) Assert.True(Files() == atStop, name + " sent after the stop");
        Assert.DoesNotContain(rig.Controller.Lines, l => l is "$X" or "$H");
    }
}
