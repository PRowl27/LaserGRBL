namespace Protocol;

/// <summary>A position or an offset.</summary>
public readonly record struct Vector3m(decimal X, decimal Y, decimal Z)
{
    public static Vector3m operator +(Vector3m a, Vector3m b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3m operator -(Vector3m a, Vector3m b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3m operator *(Vector3m a, decimal factor) => new(a.X * factor, a.Y * factor, a.Z * factor);
}

public enum MachineState { Unknown, Idle, Run, Hold, Jog, Alarm, Door, Check, Home, Sleep }

/// <summary>One line from GRBL. Numbers are as GRBL printed them: in inches if $13=1.</summary>
public abstract record GrblResponse
{
    private GrblResponse() { }

    public sealed record Empty : GrblResponse;

    public sealed record Ok : GrblResponse;

    /// <summary>Old versions send a text instead of a number. Then the number is 0.</summary>
    public sealed record Error(int Code, string Text = "") : GrblResponse;

    /// <summary>The number is 0 if it cannot be read: it is an alarm all the same.</summary>
    public sealed record Alarm(int Code) : GrblResponse;

    public sealed record Greeting(string Text, string Family, int Major, int Minor, string Letter) : GrblResponse;

    public sealed record Setting(int Number, string Value) : GrblResponse;

    public sealed record Version(string Text) : GrblResponse;

    public sealed record Options(string Letters, int PlannerBlocks, int ReceiveBuffer) : GrblResponse;

    public sealed record ParserState(IReadOnlyList<string> Words) : GrblResponse;

    /// <summary>A stored position or offset. TLO has only Z. Success is only known for PRB.</summary>
    public sealed record Offset(string Name, Vector3m Value, bool? Success = null) : GrblResponse;

    public sealed record Message(string Text) : GrblResponse;

    /// <summary>The answer to ?. A field that GRBL did not send is null; it sends some of them only now and then.</summary>
    public sealed record Status(MachineState State, string StateText, int? SubState) : GrblResponse
    {
        public Vector3m? MachinePosition { get; init; }
        public Vector3m? WorkPosition { get; init; }
        public Vector3m? WorkOffset { get; init; }
        public decimal? Feed { get; init; }
        public decimal? Power { get; init; }
        public (int Feed, int Rapid, int Power)? Overrides { get; init; }
        public (int Blocks, int Bytes)? Buffer { get; init; }
        /// <summary>GRBL leaves this field out if no input is active.</summary>
        public string Pins { get; init; } = "";
        public string? Accessories { get; init; }
        public int? LineNumber { get; init; }
    }

    public sealed record Unknown(string Line) : GrblResponse;
}
