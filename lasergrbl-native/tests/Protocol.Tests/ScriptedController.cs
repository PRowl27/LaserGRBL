using System.Text;

namespace Protocol.Tests;

/// <summary>
/// A controller whose answers the test decides. It records what it receives, and notices when its buffer of 128 bytes would overflow,
/// which the simulated GRBL does not.
/// </summary>
internal sealed class ScriptedController : Stream
{
    public const string Grbl11 = "Grbl 1.1h ['$' for help]";

    private readonly object mLock = new();
    private readonly Queue<byte> mOutput = new();
    private readonly StringBuilder mLine = new();
    private readonly Queue<int> mUnanswered = new();
    private bool mReading, mClosed;
    private Exception? mReadError;

    public string Greeting = Grbl11;
    public bool AnswersReset = true;
    /// <summary>The answer to ?. Null: none.</summary>
    public string? Status = "<Idle|MPos:0.000,0.000,0.000|FS:0,0|WCO:0.000,0.000,0.000>";
    public string Version = "[VER:1.1h.20190830:]";
    public string Inches = "0";
    /// <summary>The answer to a line. Null: the test answers later with Say.</summary>
    public Func<string, string[]?> Answer = _ => ["ok"];
    /// <summary>Called for every real-time byte, before the usual answer.</summary>
    public Action<RealtimeCommand>? OnCommand;
    public string[] MoreSettings = [];
    public int ReadSize = int.MaxValue;
    public bool FailWrites;
    public ManualResetEventSlim? BlockWrites;

    public readonly List<string> Lines = [];
    public readonly List<byte> Realtime = [];
    public readonly List<byte> Bytes = [];
    public int MostUnanswered;
    public bool Closed { get { lock (mLock) return mClosed; } }

    /// <summary>The lines that were sent, without the queries of connecting.</summary>
    public string[] UserLines { get { lock (mLock) return [.. Lines.Where(l => l is not ("$I" or "$$" or "$G" or "$#"))]; } }
    public int Count(RealtimeCommand command) { lock (mLock) return Realtime.Count(b => b == (byte)command); }

    public void Say(params string[] lines)
    {
        lock (mLock)
        {
            foreach (string line in lines)
            {
                if (line == "ok" || line.StartsWith("error:")) mUnanswered.TryDequeue(out int _);
                if (line.StartsWith("Grbl")) mUnanswered.Clear();
                foreach (byte b in Encoding.Latin1.GetBytes(line + "\r\n")) mOutput.Enqueue(b);
            }
            Monitor.PulseAll(mLock);
        }
    }

    public void SayRaw(string text)
    {
        lock (mLock)
        {
            foreach (byte b in Encoding.Latin1.GetBytes(text)) mOutput.Enqueue(b);
            Monitor.PulseAll(mLock);
        }
    }

    public void BreakReading(Exception? error = null)
    {
        lock (mLock) { mReadError = error ?? new EndOfStreamException(); Monitor.PulseAll(mLock); }
    }

    /// <summary>Waits until everything was read and processed, and the connection waits for more.</summary>
    public void WaitUntilRead()
    {
        lock (mLock)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            while (!mClosed && mReadError == null && !(mReading && mOutput.Count == 0))
                if (!Monitor.Wait(mLock, 1000) && DateTime.UtcNow > end) throw new TimeoutException("The connection does not read.");
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (mLock)
        {
            while (mOutput.Count == 0)
            {
                if (mReadError is EndOfStreamException) return 0;
                if (mReadError != null) throw mReadError;
                ObjectDisposedException.ThrowIf(mClosed, this);
                mReading = true;
                Monitor.PulseAll(mLock);
                Monitor.Wait(mLock);
            }
            mReading = false;
            int size = Math.Min(Math.Min(count, ReadSize), mOutput.Count);
            for (int i = 0; i < size; i++) buffer[offset + i] = mOutput.Dequeue();
            return size;
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (BlockWrites != null)
        {
            BlockWrites.Set();
            lock (mLock) while (!mClosed) Monitor.Wait(mLock);
        }
        ObjectDisposedException.ThrowIf(Closed, this);
        if (FailWrites) throw new IOException("unplugged");
        lock (mLock)
        {
            foreach (byte b in buffer.AsSpan(offset, count))
            {
                Bytes.Add(b);
                if (Enum.IsDefined((RealtimeCommand)b)) OnRealtime((RealtimeCommand)b);
                else if (b != '\n') mLine.Append((char)b);
                else
                {
                    string line = mLine.ToString();
                    mLine.Clear();
                    Lines.Add(line);
                    mUnanswered.Enqueue(line.Length + 1);
                    MostUnanswered = Math.Max(MostUnanswered, mUnanswered.Sum());
                    string[]? answer = line switch
                    {
                        "$I" => [Version, "[OPT:V,15,128]", "ok"],
                        "$$" => ["$13=" + Inches, "$30=1000", "$31=0", "$32=1", "$110=500.000", .. MoreSettings, "ok"],
                        "$G" => ["[GC:G0 G54 G17 G21 G90 G94 M5 M9 T0 F0 S0]", "ok"],
                        "$#" => ["[G54:0.000,0.000,0.000]", "ok"],
                        _ => null
                    };
                    if (Answer(line) is var own && (own == null || own is not ["ok"])) answer = own;
                    else answer ??= own;
                    if (answer != null) Say(answer);
                }
            }
        }
    }

    private void OnRealtime(RealtimeCommand command)
    {
        Realtime.Add((byte)command);
        OnCommand?.Invoke(command);
        if (command == RealtimeCommand.StatusQuery && Status != null) Say(Status);
        if (command == RealtimeCommand.Reset)
        {
            mLine.Clear();
            if (AnswersReset) Say("", Greeting);
        }
    }

    protected override void Dispose(bool disposing)
    {
        lock (mLock) { mClosed = true; Monitor.PulseAll(mLock); }
        base.Dispose(disposing);
    }

    public override void Write(ReadOnlySpan<byte> buffer) => Write(buffer.ToArray(), 0, buffer.Length);
    public override void Flush() { }
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>A connection to a scripted controller on a clock that the test moves.</summary>
internal sealed class Rig : IDisposable
{
    public readonly FakeTime Time = new();
    public readonly ScriptedController Controller = new();
    public readonly GrblConnection Connection;
    public readonly List<TrafficLine> Traffic = [];
    public readonly List<ControllerState> States = [];

    public static readonly TimeSpan Seconds10 = TimeSpan.FromSeconds(10);

    public Rig()
    {
        Connection = new GrblConnection(Controller, Time);
        Connection.Traffic += Traffic.Add;
        Connection.StateChanged += States.Add;
    }

    public ControllerState State => Connection.State;

    /// <summary>A rig that is connected. Its controller answers every line with ok until the test changes Answer.</summary>
    public static async Task<Rig> Connected(Action<ScriptedController>? prepare = null)
    {
        var rig = new Rig();
        prepare?.Invoke(rig.Controller);
        Task connecting = rig.Connection.ConnectAsync();
        rig.Controller.Say("", rig.Controller.Greeting);
        rig.Advance(1);
        await connecting.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(ConnectionPhase.Ready, rig.State.Phase);
        return rig;
    }

    public void Advance(double seconds) => Time.Advance(TimeSpan.FromSeconds(seconds), Controller.WaitUntilRead);

    public void Say(params string[] lines)
    {
        Controller.Say(lines);
        Controller.WaitUntilRead();
    }

    public Task<CommandResult> Send(string line, CancellationToken cancel = default) => Connection.SendAsync(line, Seconds10, cancel);

    public void Dispose() => Connection.Dispose();
}

internal static class ResultExtensions
{
    /// <summary>The result of a command that must already have ended, or end within a moment.</summary>
    public static Task<CommandResult> Soon(this Task<CommandResult> task) => task.WaitAsync(TimeSpan.FromSeconds(20));

    public static async Task Is(this Task<CommandResult> task, CommandOutcome outcome, CommandFailure failure)
    { Assert.Equal(new CommandResult(outcome, null, failure), await task.Soon()); }

    public static async Task IsOk(this Task<CommandResult> task)
    { Assert.Equal(new CommandResult(CommandOutcome.Answered, new GrblResponse.Ok(), null), await task.Soon()); }

    public static async Task IsError(this Task<CommandResult> task, int code)
    { Assert.Equal(new CommandResult(CommandOutcome.Answered, new GrblResponse.Error(code), null), await task.Soon()); }
}
