namespace Protocol;

public enum JobPhase { Idle, Running, Pausing, Paused, Resuming, Stopping, Finishing, Completed, Stopped, Failed }

/// <summary>Something the user must know before a job.</summary>
/// <param name="Blocks">The job cannot start. Otherwise the user may decide.</param>
public sealed record JobIssue(bool Blocks, string Message, int? LineNumber = null);

/// <summary>How far a job is.</summary>
/// <param name="Sent">Commands of the file. Those that are not sent, such as comments, count as soon as they are passed.</param>
/// <param name="Elapsed">Without the time in which the job was paused.</param>
/// <param name="Remaining">Null if it cannot be estimated yet.</param>
/// <param name="Message">Why the job is paused or has ended, and what the user has to know about the origin.</param>
/// <param name="FailedLine">The number of the line in the file.</param>
public sealed record JobProgress(JobPhase Phase, int Sent, int Answered, int Total, TimeSpan Elapsed, TimeSpan? Remaining,
                                 string? Message, int? FailedLine)
{
    public static readonly JobProgress None = new(JobPhase.Idle, 0, 0, 0, TimeSpan.Zero, null, null, null);

    /// <summary>A job is going on, or a stop is not finished.</summary>
    public bool IsActive => Phase is not (JobPhase.Idle or JobPhase.Completed or JobPhase.Stopped or JobPhase.Failed);
}
