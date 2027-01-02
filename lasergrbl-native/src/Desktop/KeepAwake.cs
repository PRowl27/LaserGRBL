using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Desktop;

/// <summary>
/// Keeps the computer from falling asleep by itself until it is disposed. The screen may go dark. Closing the lid of a laptop still
/// puts it to sleep.
/// </summary>
public sealed class KeepAwake : IDisposable
{
    private const string Failed = "The computer may fall asleep during the job, which would stop it. Switch off automatic sleep in the system settings.";
    private const string Name = "LaserGRBL: laser job";

    private uint? mAssertion;
    private Process? mInhibitor;

    /// <summary>A message for the user if it did not work. A job can run all the same.</summary>
    public string? Warning { get; private set; }

    /// <summary>It never fails: see <see cref="Warning"/>. On Linux it can take a moment.</summary>
    public static KeepAwake Begin()
    {
        var awake = new KeepAwake();
        bool works = OperatingSystem.IsMacOS() ? awake.BeginMac() : OperatingSystem.IsLinux() && awake.BeginLinux();
        if (!works) awake.Warning = Failed;
        return awake;
    }

    private bool BeginMac()
    {
        IntPtr type = CFStringCreateWithCString(0, "PreventUserIdleSystemSleep", Utf8), name = CFStringCreateWithCString(0, Name, Utf8);
        try
        {
            if (type == 0 || name == 0 || IOPMAssertionCreateWithName(type, AssertionLevelOn, name, out uint assertion) != 0) return false;
            mAssertion = assertion;
            return true;
        }
        finally
        {
            if (type != 0) CFRelease(type);
            if (name != 0) CFRelease(name);
        }
    }

    //It holds its lock as long as cat runs, and cat ends with its input, also if the application crashes
    private bool BeginLinux()
    {
        try
        {
            mInhibitor = Process.Start(new ProcessStartInfo("systemd-inhibit", ["--what=idle:sleep", "--who=LaserGRBL", "--why=Laser job", "cat"])
            { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true });
            //Without the service, it ends at once
            if (mInhibitor?.WaitForExit(200) == false) return true;
            mInhibitor?.Dispose();
            mInhibitor = null;
            return false;
        }
        catch (Win32Exception) { return false; }        //it is not installed
    }

    public void Dispose()
    {
        if (mAssertion is { } assertion) IOPMAssertionRelease(assertion);
        mAssertion = null;
        try { mInhibitor?.StandardInput.Close(); }
        catch (IOException) { }                         //it has ended already
        mInhibitor?.Dispose();
        mInhibitor = null;
    }

    private const uint Utf8 = 0x08000100, AssertionLevelOn = 255;
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";

    [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, uint encoding);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
    [DllImport(IOKit)] private static extern int IOPMAssertionCreateWithName(IntPtr type, uint level, IntPtr name, out uint assertion);
    [DllImport(IOKit)] private static extern int IOPMAssertionRelease(uint assertion);
}
