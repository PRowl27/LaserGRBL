using System.IO.Ports;
using System.Runtime.InteropServices;

namespace Serial;

/// <param name="Path">What <see cref="SerialPorts.Open"/> needs.</param>
/// <param name="Display">What the user sees.</param>
public sealed record SerialPortName(string Path, string Display);

/// <summary>The serial ports of this computer. Listing them opens none.</summary>
public static class SerialPorts
{
    public const int DefaultBaudRate = 115200;
    public static readonly IReadOnlyList<int> BaudRates = [9600, 19200, 38400, 57600, 115200, 230400, 250000, 460800, 921600];

    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(1);

    public static IReadOnlyList<SerialPortName> List()
    {
        try
        {
            if (OperatingSystem.IsMacOS()) return ListMac("/dev");
            if (OperatingSystem.IsLinux()) return ListLinux("/dev");
            return [.. SerialPort.GetPortNames().Distinct().Order(StringComparer.OrdinalIgnoreCase).Select(n => new SerialPortName(n, n))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return []; }
    }

    //Opening a /dev/tty.* can wait forever, so only cu.* is listed
    internal static IReadOnlyList<SerialPortName> ListMac(string folder)
    {
        return [.. Names(folder, "cu.")
            .Where(n => !n.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) && n is not ("cu.debug-console" or "cu.wlan-debug"))
            .Select(n => new SerialPortName(Path.Combine(folder, n), n["cu.".Length..]))];
    }

    internal static IReadOnlyList<SerialPortName> ListLinux(string folder)
    {
        //Links whose names say what is connected
        var products = new Dictionary<string, string>();
        string links = Path.Combine(folder, "serial", "by-id");
        if (Directory.Exists(links))
            foreach (FileInfo link in new DirectoryInfo(links).EnumerateFiles())
                if (link.LinkTarget is { } target) products.TryAdd(Path.GetFileName(target), link.Name);

        return [.. Names(folder, "ttyUSB").Concat(Names(folder, "ttyACM"))
            .Select(n => new SerialPortName(Path.Combine(folder, n), products.TryGetValue(n, out string? product) ? $"{n} ({product})" : n))];
    }

    private static IEnumerable<string> Names(string folder, string start)
    {
        return Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)!)
            .Where(n => n.StartsWith(start, StringComparison.Ordinal)).Order(StringComparer.Ordinal);
    }

    /// <summary>Opens a port. Some controllers restart when this happens. Disposing the stream closes the port and ends a waiting Read.</summary>
    /// <exception cref="IOException">It cannot be opened. The message is for the user.</exception>
    public static Stream Open(string name, int baudRate)
    {
        //DtrEnable and RtsEnable stay as they are: off. Setting or reading them fails on a virtual terminal
        var port = new SerialPort(name, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None, ReadTimeout = SerialPort.InfiniteTimeout, WriteTimeout = (int)WriteTimeout.TotalMilliseconds
        };
        try
        {
            port.Open();
            port.DiscardInBuffer();
            port.DiscardOutBuffer();
            return new PortStream(port);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            port.Dispose();
            throw new IOException(Problem(name, e), e);
        }
    }

    internal static string Problem(string name, Exception e)
    {
        const int busy = 16;        //EBUSY on macOS and Linux
        bool windows = OperatingSystem.IsWindows();
        if (e is FileNotFoundException or DirectoryNotFoundException || (!windows && !File.Exists(name)))
            return $"The port {name} was not found. Is the cable connected?";
        if (windows ? e is UnauthorizedAccessException : IsError(e, busy))
            return $"The port {name} is in use by another program.";
        if (e is UnauthorizedAccessException)
            return $"There is no permission to open the port {name}." + (OperatingSystem.IsLinux() ? " Add your user to the dialout group and log in again." : "");
        return $"The port {name} could not be opened: {e.Message}";
    }

    private static bool IsError(Exception? e, int number)
    {
        for (; e != null; e = e.InnerException)
            if (e.HResult == number || (e is ExternalException x && x.ErrorCode == number)) return true;
        return false;
    }

    /// <summary>The port's own stream. Closing it closes the port, once.</summary>
    private sealed class PortStream(SerialPort port) : Stream
    {
        private readonly Stream mStream = port.BaseStream;
        private int mClosed;

        public override int Read(byte[] buffer, int offset, int count) => mStream.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => mStream.Write(buffer, offset, count);

        //The bytes are on their way already. Waiting until the last one has left would only hold up the sender
        public override void Flush() { }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref mClosed, 1) == 0)
            {
                try { port.Dispose(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }     //the cable was pulled out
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
}
