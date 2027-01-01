namespace Protocol;

/// <summary>NoAnswer: the line was sent, and GRBL may still carry it out.</summary>
public enum CommandOutcome { Answered, NotSent, NoAnswer }

/// <summary>Why a command has no answer.</summary>
public enum CommandFailure { Cancelled, TimedOut, CommandOverdue, JobActive, NotAllowed, Alarm, ControllerRestarted, Disconnected }

/// <summary>The end of a command. Response is Ok or Error if it was answered.</summary>
public sealed record CommandResult(CommandOutcome Outcome, GrblResponse? Response, CommandFailure? Failure);

/// <summary>Bytes that GRBL carries out at once, before everything in its buffer.</summary>
public enum RealtimeCommand : byte { Reset = 0x18, StatusQuery = (byte)'?', Resume = (byte)'~', Hold = (byte)'!', CancelJog = 0x85 }

public enum TrafficDirection { Received, Sent, Realtime }

/// <summary>Late: its caller had stopped waiting. Unexpected: an answer without a command, or a restart that nobody asked for.</summary>
public enum TrafficNote { None, Late, Unexpected }

public sealed record TrafficLine(DateTimeOffset Time, TrafficDirection Direction, string Text, TrafficNote Note);

/// <summary>While it exists, only its owner can send lines. Real-time commands are always possible.</summary>
public sealed class JobLease : IDisposable
{
    private readonly GrblConnection mConnection;

    internal JobLease(GrblConnection connection) { mConnection = connection; }

    public void Dispose() => mConnection.EndJob(this);
}
