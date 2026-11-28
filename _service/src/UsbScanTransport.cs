using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// Transport for the stock Microsoft usbscan.sys driver. No driver replacement,
// no admin rights: \\.\Usbscan0 exposes bulk OUT 0x01 and bulk IN 0x82 of MF4010.
//
// Rules learned on the real device:
//   1. A command is written exactly ONCE. Re-writing start_session/activate
//      after a timeout wedges the scanner.
//   2. The driver's own timeouts (set below) are what makes a read return.
//      Synchronous ReadFile/WriteFile with a NULL overlapped is the mode this
//      scanner has been proven with. Manual CancelIoEx on a bulk IN leaves
//      usbscan.sys in a state where every following command returns error 995.
internal sealed class UsbScanTransport : IPixmaTransport
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;

    private const uint IOCTL_SET_TIMEOUT = 0x8000202C;

    private const int WRITE_TIMEOUT_MS = 5000;
    private const int READ_TIMEOUT_MS = 1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct UsbScanTimeout { public uint Read, Write, Event; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec,
        uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr h, byte[] buf, uint count,
        out uint written, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr h, byte[] buf, uint count,
        out uint read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, uint inSize,
        IntPtr outBuf, uint outSize, out uint ret, IntPtr ov);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private IntPtr _h;

    public UsbScanTransport(string path)
    {
        _h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (_h == new IntPtr(-1))
            throw new IOException("Не удалось открыть " + path + " (код " + Marshal.GetLastWin32Error() + ")");
        SetTimeouts(READ_TIMEOUT_MS, WRITE_TIMEOUT_MS, 1000);
    }

    private void SetTimeouts(uint read, uint write, uint ev)
    {
        UsbScanTimeout t = new UsbScanTimeout { Read = read, Write = write, Event = ev };
        IntPtr p = Marshal.AllocHGlobal(12);
        try
        {
            Marshal.StructureToPtr(t, p, false);
            uint r;
            if (!DeviceIoControl(_h, IOCTL_SET_TIMEOUT, p, 12, IntPtr.Zero, 0, out r, IntPtr.Zero))
                throw new IOException("SET_TIMEOUT error " + Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    // Returns false only for a benign IN timeout: the device has no data right
    // now. No URB is cancelled by us, so the pipe stays usable.
    private bool Transfer(byte[] buffer, int count, bool writing, out uint transferred)
    {
        bool ok = writing
            ? WriteFile(_h, buffer, (uint)count, out transferred, IntPtr.Zero)
            : ReadFile(_h, buffer, (uint)count, out transferred, IntPtr.Zero);
        if (ok) return true;

        int err = Marshal.GetLastWin32Error();
        if (!writing && (err == 995 || err == 1167 || err == 1213 || err == 31))
            return false;
        throw new IOException((writing ? "WriteFile" : "ReadFile") + " error " + err);
    }

    private void Write(byte[] data)
    {
        uint written;
        Transfer(data, data.Length, true, out written);
        if (written != data.Length)
            throw new IOException("short write " + written + "/" + data.Length);
    }

    private int ReadSome(byte[] buf, int offset, int count)
    {
        byte[] tmp = new byte[count];
        uint n;
        if (!Transfer(tmp, count, false, out n)) return -1;
        Array.Copy(tmp, 0, buf, offset, (int)n);
        if (n == 0) return -1;
        return (int)n;
    }

    public byte[] Transaction(byte[] command, int expectedLen, int timeoutMs)
    {
        // Exactly one write, as in sane-backends pixma_cmd_transaction().
        Write(command);

        byte[] result = new byte[expectedLen];
        int got = 0;
        DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
        while (got < expectedLen && DateTime.Now < end)
        {
            int n = ReadSome(result, got, expectedLen - got);
            if (n > 0) got += n;
            else Thread.Sleep(20);
        }
        return got == expectedLen ? result : null;
    }

    public byte[] ReadBulk(int count, int timeoutMs)
    {
        byte[] result = new byte[count];
        int got = 0;
        DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
        while (got < count && DateTime.Now < end)
        {
            // Same chunk sizes SANE uses: 4096 bytes, otherwise a multiple of
            // 512, otherwise the tail.
            int remaining = count - got;
            int chunk = remaining >= 4096 ? 4096
                : (remaining < 512 ? remaining : remaining - (remaining % 512));
            int n = ReadSome(result, got, chunk);
            if (n > 0)
            {
                got += n;
                // Refresh deadline while data is flowing.
                end = DateTime.Now.AddMilliseconds(timeoutMs);
            }
            else Thread.Sleep(10);
        }
        // Never continue with a partially read block: the next 8-byte header
        // would be taken from image data and the carriage would be left in the
        // middle of the glass.
        if (got < count)
            throw new IOException("read_image: короткий блок " + got + "/" + count);
        return result;
    }

    public byte[] ReadInterrupt(int timeoutMs)
    {
        // Interrupt packets only carry button/status notifications. Ignoring
        // them is safe for flatbed scans and avoids a 1-second wait per block.
        return null;
    }

    public void Dispose()
    {
        if (_h != IntPtr.Zero) { CloseHandle(_h); _h = IntPtr.Zero; }
    }
}
