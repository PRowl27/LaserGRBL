using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Serial;

namespace Protocol.Tests;

/// <summary>A test that needs a virtual terminal, which Windows does not have.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class TerminalFactAttribute : FactAttribute
{
    public TerminalFactAttribute() { if (OperatingSystem.IsWindows()) Skip = "Windows has no virtual terminals of this kind."; }
}

/// <summary>A virtual terminal that the test creates itself. Port is its name; a scripted controller is at the other end.</summary>
internal sealed class VirtualTerminal : IDisposable
{
    [DllImport("libc", SetLastError = true)]
    private static extern int openpty(out int master, out int slave, byte[] name, IntPtr settings, IntPtr size);

    private readonly SafeFileHandle mMaster, mSlave;
    private readonly FileStream mStream;
    private readonly ScriptedController mController;
    public readonly string Port;

    public VirtualTerminal(ScriptedController controller)
    {
        var name = new byte[256];
        Assert.Equal(0, openpty(out int master, out int slave, name, 0, 0));
        mMaster = new SafeFileHandle(master, true);
        mSlave = new SafeFileHandle(slave, true);
        mStream = new FileStream(mMaster, FileAccess.ReadWrite, 0);
        Port = System.Text.Encoding.ASCII.GetString(name, 0, Array.IndexOf(name, (byte)0));
        Assert.Matches("^/dev/(ttys|pts/)[0-9]+$", Port);       //never a real port
        mController = controller;
        Copy(mStream, controller);
        Copy(controller, mStream);
    }

    private static void Copy(Stream from, Stream to)
    {
        new Thread(() =>
        {
            var buffer = new byte[256];
            try
            {
                while (from.Read(buffer, 0, buffer.Length) is > 0 and int count) to.Write(buffer, 0, count);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException) { }
        }) { IsBackground = true }.Start();
    }

    /// <summary>As if the cable were pulled out.</summary>
    public void Unplug()
    {
        mSlave.Dispose();
        mController.Dispose();
        mStream.Dispose();
    }

    public void Dispose() => Unplug();
}

/// <summary>The serial port. No test opens a port that it did not create.</summary>
public class SerialPortTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private static async Task<(GrblConnection Connection, Stream Stream)> Connect(VirtualTerminal terminal, ScriptedController controller)
    {
        Stream stream = SerialPorts.Open(terminal.Port, SerialPorts.DefaultBaudRate);
        var connection = new GrblConnection(stream, TimeProvider.System);
        Task connecting = connection.ConnectAsync();
        controller.Say("", ScriptedController.Grbl11);
        await connecting.WaitAsync(Limit);
        return (connection, stream);
    }

    [TerminalFact]
    public async Task ConnectsAndSendsAThousandLines()
    {
        var controller = new ScriptedController();
        using var terminal = new VirtualTerminal(controller);
        (GrblConnection connection, _) = await Connect(terminal, controller);
        using (connection)
        {
            Assert.Equal((ConnectionPhase.Ready, ControllerCompatibility.Supported), (connection.State.Phase, connection.State.Compatibility));
            string[] lines = [.. Enumerable.Range(0, 1000).Select(i => $"G1X{i}Y{i * 7 % 100}S{i}F1000")];
            foreach (CommandResult result in await Task.WhenAll(lines.Select(l => connection.SendAsync(l, Limit)))) Assert.IsType<GrblResponse.Ok>(result.Response);
            Assert.Equal(lines, controller.UserLines);
            Assert.InRange(controller.MostUnanswered, 1, 127);
            //All bytes get through unchanged, also those above 127
            connection.SendRealtime(RealtimeCommand.CancelJog);
            connection.SendRealtime(RealtimeCommand.Hold);
            await Until(() => controller.Count(RealtimeCommand.CancelJog) == 1 && controller.Count(RealtimeCommand.Hold) == 1);
        }
    }

    [TerminalFact]
    public async Task ClosingEndsAWaitingRead()
    {
        using var terminal = new VirtualTerminal(new ScriptedController());
        Stream stream = SerialPorts.Open(terminal.Port, 115200);
        var reading = new TaskCompletionSource<Exception?>();
        new Thread(() =>
        {
            try { reading.SetResult(stream.Read(new byte[10], 0, 10) == 0 ? null : new InvalidOperationException("There was something to read.")); }
            catch (Exception e) { reading.SetResult(e); }
        }) { IsBackground = true }.Start();
        await Task.Delay(100);
        stream.Dispose();
        stream.Dispose();
        Assert.True(await reading.Task.WaitAsync(Limit) is null or ObjectDisposedException or IOException or OperationCanceledException);
        SerialPorts.Open(terminal.Port, 115200).Dispose();      //it is free again
    }

    [TerminalFact]
    public async Task UnpluggingEndsTheConnection()
    {
        var controller = new ScriptedController();
        using var terminal = new VirtualTerminal(controller);
        (GrblConnection connection, Stream stream) = await Connect(terminal, controller);
        using (connection)
        {
            terminal.Unplug();
            await Until(() => connection.State.Phase == ConnectionPhase.Failed);
            Assert.StartsWith("The connection was lost: ", connection.State.Failure);
        }
        stream.Dispose();
    }

    [TerminalFact]
    public void ErrorsInWords()
    {
        Assert.Equal("The port /dev/cu.does-not-exist was not found. Is the cable connected?",
            Assert.Throws<IOException>(() => SerialPorts.Open("/dev/cu.does-not-exist", 115200)).Message);

        using var terminal = new VirtualTerminal(new ScriptedController());
        string inUse = $"The port {terminal.Port} is in use by another program.";
        Assert.Equal(inUse, SerialPorts.Problem(terminal.Port, new IOException("Resource busy", 16)));
        //macOS lets a virtual terminal be opened twice, but not a port
        if (OperatingSystem.IsLinux())
            using (SerialPorts.Open(terminal.Port, 115200))
                Assert.Equal(inUse, Assert.Throws<IOException>(() => SerialPorts.Open(terminal.Port, 115200)).Message);

        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(terminal.Port, UnixFileMode.None);
        string message = Assert.Throws<IOException>(() => SerialPorts.Open(terminal.Port, 115200)).Message;
        Assert.StartsWith($"There is no permission to open the port {terminal.Port}.", message);
        Assert.Equal(OperatingSystem.IsLinux(), message.Contains("dialout"));
    }

    [Fact]
    public void ListsPortsOfAMac()
    {
        string folder = Directory.CreateTempSubdirectory("ports-").FullName;
        try
        {
            foreach (string name in new[] { "cu.usbserial-1", "tty.usbserial-1", "cu.Bluetooth-Incoming-Port", "cu.debug-console", "cu.wlan-debug", "cu.usbmodem2", "null" })
                File.WriteAllText(Path.Combine(folder, name), "");
            Assert.Equal([new(Path.Combine(folder, "cu.usbmodem2"), "usbmodem2"), new(Path.Combine(folder, "cu.usbserial-1"), "usbserial-1")], SerialPorts.ListMac(folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [TerminalFact]      //links need special rights on Windows
    public void ListsPortsOfLinux()
    {
        string folder = Directory.CreateTempSubdirectory("ports-").FullName;
        try
        {
            foreach (string name in new[] { "ttyACM0", "ttyUSB1", "ttyUSB0", "tty1", "ttyS0" }) File.WriteAllText(Path.Combine(folder, name), "");
            Assert.Equal(["ttyUSB0", "ttyUSB1", "ttyACM0"], SerialPorts.ListLinux(folder).Select(p => p.Display));
            string links = Directory.CreateDirectory(Path.Combine(folder, "serial", "by-id")).FullName;
            File.CreateSymbolicLink(Path.Combine(links, "usb-1a86_USB_Serial-if00-port0"), "../../ttyUSB1");
            Assert.Equal(["ttyUSB0", "ttyUSB1 (usb-1a86_USB_Serial-if00-port0)", "ttyACM0"], SerialPorts.ListLinux(folder).Select(p => p.Display));
            Assert.Equal(Path.Combine(folder, "ttyUSB1"), SerialPorts.ListLinux(folder)[1].Path);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ListingThisComputerDoesNotFail() => Assert.NotNull(SerialPorts.List());

    private static async Task Until(Func<bool> condition)
    {
        DateTime end = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "It did not happen.");
            await Task.Delay(10);
        }
    }
}
