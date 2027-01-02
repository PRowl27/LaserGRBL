using System.Globalization;
using System.Threading.Channels;
using Protocol;

namespace Desktop;

/// <summary>
/// Writes everything that is sent and received to a file, in the format of the original. One file for each connection. Writing never
/// holds up the connection, and a problem with the file never reaches it.
/// </summary>
public sealed class TrafficLog : IAsyncDisposable
{
    private const int MaxFiles = 10;
    private const long MaxBytes = 20_000_000;
    private const string NameFormat = "yyyy-MM-dd HH-mm-ss";

    private readonly Channel<TrafficLine> mLines = Channel.CreateUnbounded<TrafficLine>(new UnboundedChannelOptions { SingleReader = true });
    private readonly DateTimeOffset mStart;
    private readonly long mMaxBytes;
    private readonly Task mWriting;

    /// <param name="start">The time of the connection, for the name of the file and the times in it.</param>
    public TrafficLog(string folder, DateTimeOffset start, long maxBytes = MaxBytes)
    {
        mStart = start;
        mMaxBytes = maxBytes;
        mWriting = Task.Run(() => WriteAll(folder));
    }

    /// <summary>The file, as soon as it exists.</summary>
    public string? Path { get; private set; }
    /// <summary>Why nothing more is written.</summary>
    public string? Failure { get; private set; }

    public void Add(TrafficLine line) => mLines.Writer.TryWrite(line);

    private async Task WriteAll(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await using FileStream file = Create(folder);
            DeleteOld(folder);
            await using var writer = new StreamWriter(file);
            long size = 0;
            int count = 0;
            await foreach (TrafficLine line in mLines.Reader.ReadAllAsync())
            {
                if (size >= mMaxBytes) continue;
                string text = Format(count++, line.Time - mStart, line);
                size += text.Length;
                await writer.WriteAsync(text);
                if (size >= mMaxBytes) await writer.WriteAsync(Format(count, line.Time - mStart, "log", "The file is full."));
                if (!mLines.Reader.TryPeek(out _)) await writer.FlushAsync();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Failure = "The traffic log could not be written: " + e.Message;
            mLines.Writer.TryComplete();
            while (mLines.Reader.TryRead(out _)) { }
        }
    }

    private FileStream Create(string folder)
    {
        string name = mStart.ToLocalTime().ToString(NameFormat, CultureInfo.InvariantCulture);
        for (int i = 1; ; i++)
        {
            string path = System.IO.Path.Combine(folder, name + (i == 1 ? "" : FormattableString.Invariant($" ({i})")) + ".txt");
            try
            {
                var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                Path = path;
                return file;
            }
            catch (IOException) when (File.Exists(path) && i < 100) { }
        }
    }

    private void DeleteOld(string folder)
    {
        //Only files with a name that this class gives
        IEnumerable<string> old = Directory.EnumerateFiles(folder, "*.txt").Where(p => p != Path && IsOurs(System.IO.Path.GetFileNameWithoutExtension(p)))
            .OrderByDescending(p => System.IO.Path.GetFileNameWithoutExtension(p), StringComparer.Ordinal).Skip(MaxFiles - 1);
        foreach (string path in old.ToArray())
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      //next time
        }
    }

    private static bool IsOurs(string name)
    {
        int length = NameFormat.Length;
        return name.Length >= length && DateTime.TryParseExact(name[..length], NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && (name.Length == length || (name[length..].StartsWith(" (", StringComparison.Ordinal) && name.EndsWith(')')));
    }

    /// <summary>As the original writes it. Real-time commands have their own word, and a note of the connection comes last.</summary>
    private static string Format(int count, TimeSpan time, TrafficLine line)
    {
        string direction = line.Direction switch { TrafficDirection.Received => "rx", TrafficDirection.Sent => "tx", _ => "rt" };
        return Format(count, time, direction, line.Text + (line.Note == TrafficNote.None ? "" : "\t" + line.Note));
    }

    private static string Format(int count, TimeSpan time, string direction, string text)
    { return FormattableString.Invariant($"{count:00000}\t{(long)time.TotalMilliseconds:00000000}\t{direction}\t{text}\n"); }

    /// <summary>Writes what is left and closes the file.</summary>
    public async ValueTask DisposeAsync()
    {
        mLines.Writer.TryComplete();
        await mWriting.ConfigureAwait(false);
    }
}
