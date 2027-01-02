using System.Diagnostics;
using System.Globalization;

namespace Protocol.Tests;

/// <summary>A test that needs the simulated GRBL. Without it, the test is reported as skipped.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class SimulatedFactAttribute : FactAttribute
{
    public SimulatedFactAttribute()
    { if (SimulatedGrblProcess.Program == null) Skip = "The simulated GRBL was not built: run tests/SimulatedGrbl/build.sh"; }
}

/// <summary>GRBL's own firmware as a program of this computer. It is the only thing that tests may call a controller besides the scripted one.</summary>
internal sealed class SimulatedGrblProcess : Stream
{
    public static readonly string? Program = Find();

    /// <summary>
    /// How many may run at the same time. Each one keeps two processors busy, and with too little time its clock falls behind.
    /// So other long tests take a place here too.
    /// </summary>
    public static readonly SemaphoreSlim Room = new(Math.Clamp(Environment.ProcessorCount / 4, 1, 5));

    private readonly Process mProcess;
    private readonly Stream mInput, mOutput;
    private readonly string mFolder;
    private int mClosed;

    private static string? Find()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string path = Path.Combine(folder.FullName, "tests", "SimulatedGrbl", "bin", "grbl_sim.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <param name="speed">How much faster than in reality, at most. Use 1 to see what happens during a pause or a stop.</param>
    public static async Task<SimulatedGrblProcess> Start(int speed = 20)
    {
        await Room.WaitAsync();
        try { return new SimulatedGrblProcess(speed); }
        catch
        {
            Room.Release();
            throw;
        }
    }

    private SimulatedGrblProcess(int speed)
    {
        //It keeps its memory in a file in the current folder, so each one gets its own
        mFolder = Directory.CreateTempSubdirectory("simulated-grbl-").FullName;
        mProcess = Process.Start(new ProcessStartInfo(Program!, ["-n", "-t", speed.ToString(CultureInfo.InvariantCulture), "-r", "0.01", "-s", "step.out", "-b", "block.out"])
        {
            WorkingDirectory = mFolder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        mProcess.ErrorDataReceived += (_, _) => { };
        mProcess.BeginErrorReadLine();
        mInput = mProcess.StandardInput.BaseStream;
        mOutput = mProcess.StandardOutput.BaseStream;
    }

    public void Kill() => mProcess.Kill();

    /// <summary>Time in seconds, position in steps and laser output from 0 to 255, every 0.01 s. There is nothing for times without a movement.</summary>
    public (double Time, int X, int Y, int Laser)[] Recording()
    {
        using var reader = new StreamReader(new FileStream(Path.Combine(mFolder, "step.out"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var rows = new List<(double, int, int, int)>();
        foreach (string line in reader.ReadToEnd().Split('\n')[..^1])      //the last one may be incomplete
        {
            if (line.StartsWith('#')) continue;
            double[] n = [.. line.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t, CultureInfo.InvariantCulture))];
            rows.Add((n[0], (int)n[1], (int)n[2], (int)n[4]));
        }
        return [.. rows];
    }

    public override int Read(byte[] buffer, int offset, int count) => mOutput.Read(buffer, offset, count);
    public override void Write(byte[] buffer, int offset, int count) => mInput.Write(buffer, offset, count);
    public override void Flush() => mInput.Flush();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref mClosed, 1) == 0)
        {
            try
            {
                mProcess.Kill();
                mProcess.WaitForExit(5000);
                Directory.Delete(mFolder, true);
            }
            finally { Room.Release(); }
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
