namespace Protocol.Tests;

/// <summary>A clock that only moves when a test moves it.</summary>
internal sealed class FakeTime : TimeProvider
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly object mLock = new();
    private readonly List<FakeTimer> mTimers = [];
    private long mNow;      //in ticks of TimeSpan

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() { lock (mLock) return mNow; }
    public override DateTimeOffset GetUtcNow() => Start + TimeSpan.FromTicks(GetTimestamp());

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new FakeTimer(this, () => callback(state));
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Runs every timer that becomes due, in order, and calls settled after each.</summary>
    public void Advance(TimeSpan time, Action settled)
    {
        long end = GetTimestamp() + time.Ticks;
        settled();
        while (true)
        {
            FakeTimer? next;
            lock (mLock)
            {
                next = mTimers.Where(t => t.Due <= end).MinBy(t => t.Due);
                if (next == null) { mNow = end; return; }
                mNow = Math.Max(mNow, next.Due);
                next.Due += next.Period;
                if (next.Period == 0) mTimers.Remove(next);
            }
            next.Callback();
            settled();
        }
    }

    private sealed class FakeTimer(FakeTime time, Action callback) : ITimer
    {
        public readonly Action Callback = callback;
        public long Due, Period;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time.mLock)
            {
                time.mTimers.Remove(this);
                if (dueTime == Timeout.InfiniteTimeSpan) return true;
                Due = time.mNow + dueTime.Ticks;
                Period = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
                time.mTimers.Add(this);
                return true;
            }
        }

        public void Dispose() { lock (time.mLock) time.mTimers.Remove(this); }
        public ValueTask DisposeAsync() { Dispose(); return default; }
    }
}
