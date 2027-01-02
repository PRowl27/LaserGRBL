using Core.GCode;

namespace Protocol;

/// <summary>Everything that is checked before a job.</summary>
public static class JobCheck
{
    private const int MaxProblems = 20;
    private const decimal LowPercent = 10;

    /// <summary>The reasons against a job, those that block it first. Empty if there are none.</summary>
    public static IReadOnlyList<JobIssue> Check(GrblFile file, ControllerState state)
    {
        var blocking = new List<JobIssue>();
        var warnings = new List<JobIssue>();
        void Block(string message, int? line = null) => blocking.Add(new JobIssue(true, message, line));
        void Warn(FormattableString message) => warnings.Add(new JobIssue(false, FormattableString.Invariant(message)));

        CheckController(state, Block);
        CheckFile(file, Block);

        GrblSettings settings = state.Settings;
        ProgramRange.XYRange range = file.Range.MovingRange;
        if (range.ValidRange && (range.Width > settings.TravelX || range.Height > settings.TravelY))
            Warn($"The job is larger than the machine: {range.Width:0.#} × {range.Height:0.#} mm on {settings.TravelX:0.#} × {settings.TravelY:0.#} mm.");
        if (file.PositionIsUncertain)
            Warn($"The file uses positions that only the controller knows. The preview may be wrong.");

        if (!file.Range.DrawingRange.ValidRange)
            Warn($"No line of the file switches the laser on.");
        if (settings.MaxPower is { } max && settings.MinPower is { } min && file.Powers.Count > 0)
        {
            var scale = new PowerScale(max, min);
            decimal highest = file.Powers.Keys.Max();
            if (highest > max)
                Warn($"The highest power in the file is S{highest:0.###}. The controller limits it to S{max:0.###}, which is 100%.");
            else if (scale.IsValid && scale.Percent(highest) < LowPercent)
                Warn($"The highest power in the file, S{highest:0.###}, is only {scale.Percent(highest):0.#}%. The file was probably made for another $30 than {max:0.###}.");
            int raised = file.Powers.Where(p => p.Key < min).Sum(p => p.Value);
            if (raised > 0)
                Warn($"{raised} lines have a power below $31={min:0.###}. The controller raises it to that.");
        }
        if (file.MaxFeed > settings.MaxRateX || file.MaxFeed > settings.MaxRateY)
            Warn($"The highest speed in the file is {file.MaxFeed:0.#} mm/min. The controller limits it to {settings.MaxRateX:0.#} (X) and {settings.MaxRateY:0.#} (Y).");
        if (state is not { FeedOverride: 100, RapidOverride: 100, PowerOverride: 100 })
            Warn($"The controller changes speed or power: speed {state.FeedOverride}%, fast moves {state.RapidOverride}%, power {state.PowerOverride}%.");
        if (state.PositionDoubtful)
            Warn($"The position may be wrong since the last stop. Check the origin.");

        return [.. blocking, .. warnings];
    }

    private static void CheckController(ControllerState state, Action<string, int?> block)
    {
        if (state.Phase is ConnectionPhase.Disconnected or ConnectionPhase.Failed)
        {
            block("No controller is connected.", null);
            return;
        }
        if (state.Phase != ConnectionPhase.Ready)
            block(state.Phase == ConnectionPhase.NotResponding ? "The controller does not answer." : "The controller is not ready yet.", null);
        else if (state.Compatibility != ControllerCompatibility.Supported)
        {
            block(state.CompatibilityReason, null);
            return;
        }
        else if (state.Machine != MachineState.Idle)
            block(state.Machine == MachineState.Unknown ? "The state of the machine is not known yet." : $"The machine is not idle. Its state is {state.Machine}.", null);
        if (state.CommandOverdue)
            block("The controller has not answered the last command.", null);

        GrblSettings settings = state.Settings;
        if (settings.LaserMode != true)
            block("Laser mode is off. Without it, the laser stays on when a job is paused. Set $32=1 in the controller.", null);
        if (settings.MaxPower is not { } max || settings.MinPower is not { } min)
            block("The power range of the controller is not known. Connect again.", null);
        else if (!new PowerScale(max, min).IsValid)
            block(FormattableString.Invariant($"The power limits are wrong: $30={max} must be greater than $31={min}. The laser would be at full power all the time."), null);
        if (settings.ReportsInches == null)
            block("The unit of the position is not known. Connect again.", null);
    }

    private static void CheckFile(GrblFile file, Action<string, int?> block)
    {
        if (!file.Commands.Any(IsSent))
            block("The file has nothing to send.", null);
        foreach (GCodeProblem problem in file.Problems.Take(MaxProblems))
            block(FormattableString.Invariant($"Line {problem.LineNumber} would be refused: {problem.Text} ({GrblTexts.Error(problem.ErrorCode)})"), problem.LineNumber);
        if (file.Problems.Count > MaxProblems)
            block(FormattableString.Invariant($"{file.Problems.Count - MaxProblems} more lines would be refused."), null);
        if (file.ControllerLines.Count > 0)
            block(FormattableString.Invariant($"Controller commands in a file are not sent: line {string.Join(", ", file.ControllerLines.Take(MaxProblems))}{(file.ControllerLines.Count > MaxProblems ? ", …" : "")}"), file.ControllerLines[0]);
    }

    /// <summary>False for lines without G-code: comments and %.</summary>
    internal static bool IsSent(GrblCommand command) => !command.IsProgramMarker && GrblLine.Stored(command.SerialData).Length > 0;
}
