using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

// Implementation of the SANE "pixma" imageclass generation-1 protocol
// for Canon MF4010 / MF4018 (USB 04a9:26b4). Transports are abstracted so
// the same code can run over WinUSB or another userland USB path.
internal interface IPixmaTransport : IDisposable
{
    // send command, read exactly expectedLen bytes from bulk IN (with retries)
    byte[] Transaction(byte[] command, int expectedLen, int timeoutMs);
    // raw image data read from bulk IN
    byte[] ReadBulk(int count, int timeoutMs);
    // read one 16-byte interrupt packet, null when none arrived
    byte[] ReadInterrupt(int timeoutMs);
}

internal sealed class ScanImage
{
    public int Width;
    public int Height;
    public int Channels;
    public byte[] Pixels; // interleaved, row-major, Width*Height*Channels
}

internal sealed class PixmaIclass
{
    private const int CMDSTART = 0xDB20, CMDSELECT = 0xDD20, CMDPARAM = 0xDE20;
    private const int CMDSTATUS = 0xF320, CMDABORT = 0xEF20, CMDIMAGE = 0xD420;
    private const int CMDACTIVATE = 0xCF60, CMDERROR = 0xFF20;

    private readonly IPixmaTransport _t;
    private readonly int _dpi;
    private readonly bool _color;
    private bool _scanning;
    private bool _finished;
    private byte _lastBlock;

    public PixmaIclass(IPixmaTransport t, int dpi, bool color)
    {
        _t = t;
        _dpi = dpi;
        _color = color;
    }

    private static void BE16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
    private static void BE32(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16);
        b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }
    private static int GetBE16(byte[] b, int o) { return (b[o] << 8) | b[o + 1]; }
    private static byte Sum(byte[] b, int from, int to)
    {
        byte s = 0;
        for (int i = from; i < to; i++) s += b[i];
        return s;
    }

    // pixma_newcmd + pixma_exec (generic checksum in LAST byte).
    // MF4010 is NOT in the special iclass_exec PID list, so it uses this variant.
    private static byte[] MakeCommand(int opcode, byte[] data, int dataIn)
    {
        int len = 10 + (data == null ? 0 : data.Length);
        byte[] b = new byte[len];
        BE16(b, 0, opcode);
        BE16(b, 7, (data == null ? 0 : data.Length) + dataIn);
        if (data != null) Array.Copy(data, 0, b, 10, data.Length);
        if (len > 10) b[len - 1] = (byte)(-Sum(b, 10, len - 1));
        return b;
    }

    private byte[] Checked(byte[] cmd, int expectedLen, string name, int timeoutMs = 15000)
    {
        byte[] r = null;
        DateTime busyUntil = DateTime.Now.AddSeconds(30);
        for (;;)
        {
            r = _t.Transaction(cmd, expectedLen, timeoutMs);
            if (r == null || r.Length < 2) break;
            if (GetBE16(r, 0) != 0x1414) break; // not BUSY
            if (DateTime.Now >= busyUntil) break;
            Thread.Sleep(500);
        }
        if (Environment.GetEnvironmentVariable("MF4018_DEBUG") == "1")
        {
            string ch = "";
            for (int i = 0; i < Math.Min(24, cmd.Length); i++) ch += cmd[i].ToString("X2") + " ";
            string rh = r == null ? "(null)" : "";
            if (r != null) for (int i = 0; i < Math.Min(24, r.Length); i++) rh += r[i].ToString("X2") + " ";
            Console.WriteLine("  CMD " + name + " :: " + ch + " => " + rh);
        }
        if (r == null || r.Length < 2)
            throw new IOException(name + ": нет ответа");
        int status = GetBE16(r, 0);
        if (status != 0x0606)
        {
            string hex = "";
            for (int i = 0; i < Math.Min(r.Length, 24); i++) hex += r[i].ToString("X2") + " ";
            throw new IOException(string.Format("{0}: статус 0x{1:X4} [{2}]", name, status, hex));
        }
        return r;
    }

    private byte[] QStatus()
    {
        return QStatus(15000);
    }

    // The first status command gets a short timeout so the GUI reacts
    // quickly; later commands keep the standard timeout.
    private byte[] QStatus(int timeoutMs)
    {
        byte[] cmd = MakeCommand(CMDSTATUS, null, 12);
        return Checked(cmd, 14, "query_status", timeoutMs);
    }

    private void Activate(byte x)
    {
        byte[] d = new byte[10];
        d[0] = 1; d[3] = x;
        Checked(MakeCommand(CMDACTIVATE, d, 0), 2, "activate(" + x + ")");
    }

    private void SelectFlatbed()
    {
        byte[] d = new byte[10];
        d[0] = 1; // 1 = flatbed, 2 = ADF
        Checked(MakeCommand(CMDSELECT, d, 0), 2, "select_source");
    }

    private void SendParam(int w, int h, int rawWidth)
    {
        byte[] d = new byte[0x2e];
        BE16(d, 0x04, _dpi | 0x1000);
        BE16(d, 0x06, _dpi | 0x1000);
        BE32(d, 0x08, 0);
        BE32(d, 0x0c, 0);
        BE32(d, 0x10, (uint)rawWidth);
        BE32(d, 0x14, (uint)h);
        d[0x18] = _color ? (byte)0x08 : (byte)0x04;
        d[0x19] = _color ? (byte)24 : (byte)8;
        d[0x1f] = 0x7f;
        d[0x20] = 0xff;
        d[0x23] = 0x81;
        Checked(MakeCommand(CMDPARAM, d, 0), 2, "scan_param");
    }

    private byte[] ReadImageBlock(byte flag)
    {
        byte[] cmd = new byte[11];
        BE16(cmd, 0, CMDIMAGE);
        cmd[8] = flag;
        cmd[10] = 0x06;
        byte[] r = _t.Transaction(cmd, 8, 15000);
        if (r == null || r.Length < 8) throw new IOException("read_image: короткий ответ");
        // A completed/cancelled scan can answer with a short header. usbscan.sys
        // pads it to 8 bytes with stale 0x00/0xFF, which must NOT be read as a
        // 65535-byte image block — that is what wedges the carriage.
        if (r[0] != 0x06 || r[1] != 0x06)
            return new byte[] { r[0], r[1], 0xFF, 0, 0, 0, 0, 0 };
        if (Environment.GetEnvironmentVariable("MF4018_DEBUG") == "1")
        {
            string h = "";
            for (int i = 0; i < 8; i++) h += r[i].ToString("X2") + " ";
            Console.WriteLine("  IMAGEHDR flag=" + flag + " :: " + h);
        }
        return r;
    }

    private void DrainInterrupt()
    {
        for (int i = 0; i < 20; i++)
        {
            if (_t.ReadInterrupt(100) == null) break;
        }
    }

    // Mirrors sane-backends iclass_finish_scan() for generation 1.
    private void Finish()
    {
        // If we saw the end-of-image flag the session is already finished;
        // sending abort again here is what makes the carriage stick.
        if (!_finished)
        {
            try { Checked(MakeCommand(CMDABORT, null, 0), 2, "abort_session"); } catch { }
        }
        try { QStatus(); } catch { }
        try { QStatus(); } catch { }
        try { Activate(0); } catch { }
        try { QStatus(); } catch { }
        // 0x28 = flatbed last block (generation 1). SANE closes the session
        // with one more abort after the status/activate sequence.
        if (_lastBlock == 0x28 || _lastBlock == 0x38)
        {
            try { Checked(MakeCommand(CMDABORT, null, 0), 2, "abort_session"); } catch { }
        }
        // Give the carriage time to return home before the next command.
        Thread.Sleep(1500);
    }

    public ScanImage Scan(Action<int> progress)
    {
        int w = (640 * _dpi) / 75;
        int h = (877 * _dpi) / 75;
        int rawWidth = ((w + 31) / 32) * 32;
        int channels = _color ? 3 : 1;
        int lineBytes = rawWidth * channels;

        DrainInterrupt();
        _scanning = false;
        _finished = false;
        _lastBlock = 0;
        try
        {
        byte[] st = QStatus(4000); // short first command (as in SANE step1)
        if (st == null) throw new IOException("scanner not responding to query_status");
        Activate(0);
        Activate(4);

        Checked(MakeCommand(CMDSTART, null, 0), 2, "start_session");
        _scanning = true;
        SelectFlatbed();
        SendParam(w, h, rawWidth);

        // priming request, result discarded
        ReadImageBlock(0);

        byte[] all = new byte[(long)lineBytes * h > int.MaxValue ? int.MaxValue : lineBytes * h];
        int filled = 0;
        int emptyPolls = 0;
        byte lastInfo = 0;
        for (;;)
        {
            byte[] hdr = ReadImageBlock(4);
            if (hdr[0] != 0x06 || hdr[1] != 0x06)
            {
                // Device finished early. SANE pads the missing lines with white.
                lastInfo = 0xFF;
                _lastBlock = 0x28;
                _finished = true;
                break;
            }
            byte info = hdr[2];
            int size = GetBE16(hdr, 6);
            if (Environment.GetEnvironmentVariable("MF4018_DEBUG") == "1")
                Console.WriteLine("  block info=0x{0:X2} size={1}", info, size);
            if (size == 0)
            {
                if (++emptyPolls > 100) throw new IOException("read_image: пустые блоки слишком долго");
                System.Threading.Thread.Sleep(100);
                continue;
            }
            emptyPolls = 0;
            if (filled + size > all.Length)
            {
                byte[] bigger = new byte[Math.Max(all.Length * 2, filled + size)];
                Array.Copy(all, bigger, filled);
                all = bigger;
            }
            byte[] chunk = _t.ReadBulk(size, 15000);
            Array.Copy(chunk, 0, all, filled, chunk.Length);
            filled += chunk.Length;
            if (progress != null) progress(filled);
            if ((info & 0x38) != 0)
            {
                lastInfo = info;
                _lastBlock = (byte)(info & 0x38);
                _finished = true;
                break;
            }
            if (filled >= lineBytes * h) break;
        }
        int gotLines = Math.Min(filled / lineBytes, h);
        if (gotLines <= 0) throw new IOException("no image data");
        // SANE always returns the requested height, filling lines the device
        // did not deliver with white. Keeping full height also keeps the
        // preview-to-final crop coordinates correct.
        byte[] pixels = new byte[w * h * channels];
        for (int y = 0; y < h; y++)
        {
            int dst = y * w * channels;
            if (y >= gotLines)
            {
                for (int i = 0; i < w * channels; i++) pixels[dst + i] = 255;
                continue;
            }
            int src = y * lineBytes;
            if (!_color) Array.Copy(all, src, pixels, dst, w);
            else
            {
                for (int x = 0; x < w; x++)
                {
                    pixels[dst++] = all[src + x];
                    pixels[dst++] = all[src + rawWidth + x];
                    pixels[dst++] = all[src + 2 * rawWidth + x];
                }
            }
        }
        return new ScanImage { Width = w, Height = h, Channels = channels, Pixels = pixels };
        }
        finally
        {
            // SANE always calls iclass_finish_scan(), also after an error or
            // cancellation. Otherwise the carriage stays busy and the next
            // query_status never answers.
            if (_scanning) Finish();
        }
    }
}
