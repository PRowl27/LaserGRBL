using System.Collections.Immutable;
using System.Globalization;

namespace Protocol;

public enum ConnectionPhase { Disconnected, Connecting, Ready, NotResponding, Failed }

/// <summary>
/// All that is known about the controller. Lengths and speeds are always in mm, also if GRBL reports in inches.
/// Null means not known yet.
/// </summary>
public sealed record ControllerState
{
    private const int DefaultReceiveBuffer = 128;

    public static readonly ControllerState Initial = new();

    public ConnectionPhase Phase { get; init; }
    /// <summary>Why the phase is Failed.</summary>
    public string? Failure { get; init; }
    public ControllerCompatibility Compatibility { get; init; }
    /// <summary>The message for the user if the controller is not supported.</summary>
    public string CompatibilityReason { get; init; } = "";
    public string? Greeting { get; init; }
    public string? Version { get; init; }
    /// <summary>A command has no answer although its time is over. Nothing new is sent until it is answered or GRBL restarts.</summary>
    public bool CommandOverdue { get; init; }

    public MachineState Machine { get; init; }
    public int? SubState { get; init; }
    public int? AlarmCode { get; init; }
    public Vector3m? MachinePosition { get; init; }
    public Vector3m? WorkOffset { get; init; }
    public Vector3m? WorkPosition { get; init; }
    public decimal? Feed { get; init; }
    public decimal? Power { get; init; }
    public int FeedOverride { get; init; } = 100;
    public int RapidOverride { get; init; } = 100;
    public int PowerOverride { get; init; } = 100;
    public string Pins { get; init; } = "";
    public DateTimeOffset? LastStatus { get; init; }
    /// <summary>How many statuses arrived. It shows that one is new, also if it says the same as the last.</summary>
    public int StatusCount { get; init; }
    /// <summary>How often GRBL has restarted. Each restart clears G92 and selects G54.</summary>
    public int Restarts { get; init; }
    /// <summary>The selected coordinate system, G54 to G59.</summary>
    public string? CoordinateSystem { get; init; }
    /// <summary>
    /// The motors may have lost steps, so the machine is perhaps not where GRBL believes it is. It stays true until the user sets the
    /// origin, homes the machine or connects again.
    /// </summary>
    public bool PositionDoubtful { get; init; }
    /// <summary>How often a single command has changed the origin.</summary>
    internal int OriginChanges { get; init; }

    public int ReceiveBuffer { get; init; } = DefaultReceiveBuffer;
    public GrblSettings Settings { get; init; } = GrblSettings.Empty;
    /// <summary>The last answer to $#: G54 to G59, G28, G30, G92, TLO and PRB.</summary>
    public ImmutableDictionary<string, Vector3m> Offsets { get; init; } = ImmutableDictionary<string, Vector3m>.Empty;
    /// <summary>The last answer to $G, for example G0 G54 … F0 S0.</summary>
    public ImmutableArray<string> ParserWords { get; init; } = [];

    /// <summary>Two reported positions are the same if they differ by no more than this, in mm.</summary>
    public decimal PositionTolerance => Settings.ReportsInches == true ? 0.005m : 0.001m;

    /// <summary>The state after a line from GRBL.</summary>
    public ControllerState Apply(GrblResponse response)
    {
        switch (response)
        {
            case GrblResponse.Greeting greeting: return Restarted(greeting.Text);
            case GrblResponse.Version version: return (this with { Version = version.Text }).Judged();
            case GrblResponse.Options { ReceiveBuffer: >= 64 and <= 1024 } options: return this with { ReceiveBuffer = options.ReceiveBuffer };
            case GrblResponse.Alarm alarm: return this with { Machine = MachineState.Alarm, SubState = null, AlarmCode = alarm.Code };
            case GrblResponse.Setting setting: return Apply(setting);
            case GrblResponse.Status status: return Apply(status);
            case GrblResponse.Offset offset when Scale is { } scale:
                return this with { Offsets = Offsets.SetItem(offset.Name, offset.Value * scale) };
            case GrblResponse.ParserState words when Scale is { } scale:
                return Selected(words) with { ParserWords = [.. words.Words.Select(w => InMillimeters(w, scale))] };
            case GrblResponse.ParserState words: return Selected(words);
            default: return this;
        }
    }

    private ControllerState Selected(GrblResponse.ParserState words)
    { return this with { CoordinateSystem = words.Words.FirstOrDefault(w => w is "G54" or "G55" or "G56" or "G57" or "G58" or "G59") ?? CoordinateSystem }; }

    /// <summary>GRBL has restarted. The settings stay, because GRBL keeps them.</summary>
    internal ControllerState Restarted(string greeting)
    {
        return (WithoutLengths() with
        {
            Greeting = greeting,
            Version = greeting == Greeting ? Version : null,
            Machine = MachineState.Unknown, SubState = null, AlarmCode = null, Power = null, Pins = "",
            FeedOverride = 100, RapidOverride = 100, PowerOverride = 100,
            Restarts = Restarts + 1, CoordinateSystem = "G54",
        }).Judged();
    }

    private ControllerState Judged()
    {
        (ControllerCompatibility state, string reason) = GrblCompatibility.Judge(Greeting, Version);
        return this with { Compatibility = state, CompatibilityReason = reason };
    }

    //Null: the unit is not known, and guessing would give wrong positions
    private decimal? Scale => Settings.ReportsInches switch { true => 25.4m, false => 1m, null => null };

    private ControllerState Apply(GrblResponse.Setting setting)
    {
        ControllerState next = this with { Settings = Settings.With(setting.Number, setting.Value) };
        //The next status may have only some of the fields, so old ones in the other unit must not stay
        return next.Settings.ReportsInches == Settings.ReportsInches ? next : next.WithoutLengths();
    }

    private ControllerState WithoutLengths()
    {
        return this with
        {
            MachinePosition = null, WorkOffset = null, WorkPosition = null, Feed = null,
            Offsets = ImmutableDictionary<string, Vector3m>.Empty, ParserWords = []
        };
    }

    private ControllerState Apply(GrblResponse.Status status)
    {
        ControllerState next = this with
        {
            Machine = status.State, SubState = status.SubState, Pins = status.Pins, Power = status.Power ?? Power,
            StatusCount = StatusCount + 1,
            AlarmCode = status.State == MachineState.Alarm ? AlarmCode : null
        };
        if (status.Overrides is { } o)
            next = next with { FeedOverride = o.Feed, RapidOverride = o.Rapid, PowerOverride = o.Power };
        if (Scale is not { } scale)
            return next;

        //GRBL sends either the machine or the work position, and the offset only now and then
        Vector3m? offset = status.WorkOffset * scale ?? WorkOffset;
        Vector3m? machine = status.MachinePosition * scale, work = status.WorkPosition * scale;
        if (machine == null && work == null)
        {
            machine = MachinePosition;
            if (machine == null) work = WorkPosition;
        }
        return next with
        {
            WorkOffset = offset,
            MachinePosition = machine ?? work + offset,
            WorkPosition = work ?? machine - offset,
            Feed = status.Feed * scale ?? Feed
        };
    }

    private static string InMillimeters(string word, decimal scale)
    {
        return scale != 1 && word.StartsWith('F') && GrblResponseParser.Number(word[1..], out decimal feed)
            ? "F" + (feed * scale).ToString(CultureInfo.InvariantCulture)
            : word;
    }
}
