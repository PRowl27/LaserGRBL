using System.Diagnostics;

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

    public SimulatedGrblProcess()
    {
        //It keeps its memory in a file in the current folder, so each one gets its own
        mFolder = Directory.CreateTempSubdirectory("simulated-grbl-").FullName;
        mProcess = Process.Start(new ProcessStartInfo(Program!, ["-n", "-t", "20", "-s", "step.out", "-b", "block.out"])
        {
            WorkingDirectory = mFolder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        mProcess.ErrorDataReceived += (_, _) => { };
        mProcess.BeginErrorReadLine();
        mInput = mProcess.StandardInput.BaseStream;
        mOutput = mProcess.StandardOutput.BaseStream;
    }

    public void Kill() => mProcess.Kill();

    public override int Read(byte[] buffer, int offset, int count) => mOutput.Read(buffer, offset, count);
    public override void Write(byte[] buffer, int offset, int count) => mInput.Write(buffer, offset, count);
    public override void Flush() => mInput.Flush();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref mClosed, 1) == 0)
        {
            mProcess.Kill();
            mProcess.WaitForExit(5000);
            Directory.Delete(mFolder, true);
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
