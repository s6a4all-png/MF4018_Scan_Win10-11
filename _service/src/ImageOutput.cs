using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Image output helpers for mf4018_scan. No external dependencies.
internal static class ImageOutput
{
    // RGB (or grayscale expanded to RGB) buffer, top-down, 'stride' bytes per row.
    public static void SaveBmp(string path, byte[] pixels, int width, int height, int stride)
    {
        int rowSize = ((width * 3 + 3) / 4) * 4;
        using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((byte)'B'); w.Write((byte)'M');
            w.Write(14 + 40 + rowSize * height);
            w.Write((uint)0); w.Write(14 + 40);
            w.Write(40); w.Write(width); w.Write(height);
            w.Write((ushort)1); w.Write((ushort)24);
            w.Write(0); w.Write(rowSize * height);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            byte[] pad = new byte[rowSize - width * 3];
            bool gray = stride == width;
            for (int y = height - 1; y >= 0; y--)
            {
                int src = y * stride;
                for (int x = 0; x < width; x++)
                {
                    if (gray)
                    {
                        byte v = pixels[src + x];
                        w.Write(v); w.Write(v); w.Write(v);
                    }
                    else
                    {
                        // BMP stores B,G,R; scanner gives R,G,B.
                        w.Write(pixels[src + x * 3 + 2]);
                        w.Write(pixels[src + x * 3 + 1]);
                        w.Write(pixels[src + x * 3]);
                    }
                }
                if (pad.Length > 0) w.Write(pad);
            }
        }
    }

    public static Bitmap ToBitmap(byte[] pixels, int width, int height, int stride)
    {
        Bitmap bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        Rectangle rect = new Rectangle(0, 0, width, height);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            // ScanJob passes stride = width * channels (1 for mono, 3 for color).
            bool gray = stride == width;
            byte[] row = new byte[data.Stride];
            long basePtr = data.Scan0.ToInt64();
            for (int y = 0; y < height; y++)
            {
                int src = y * stride;
                if (gray)
                {
                    for (int x = 0; x < width; x++)
                    {
                        byte v = pixels[src + x];
                        row[x * 3] = v;
                        row[x * 3 + 1] = v;
                        row[x * 3 + 2] = v;
                    }
                }
                else
                {
                    for (int x = 0; x < width; x++)
                    {
                        // Format24bppRgb is B,G,R in memory; scanner data is R,G,B.
                        row[x * 3] = pixels[src + x * 3 + 2];
                        row[x * 3 + 1] = pixels[src + x * 3 + 1];
                        row[x * 3 + 2] = pixels[src + x * 3];
                    }
                }
                Marshal.Copy(row, 0, new IntPtr(basePtr + (long)y * data.Stride), row.Length);
            }
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    public static void SaveImage(string path, byte[] pixels, int width, int height, int stride, string format)
    {
        using (Bitmap bmp = ToBitmap(pixels, width, height, stride))
        {
            ImageFormat fmt = ImageFormat.Png;
            if (format == "jpg") fmt = ImageFormat.Jpeg;
            else if (format == "tif") fmt = ImageFormat.Tiff;
            else if (format == "bmp") fmt = ImageFormat.Bmp;
            if (format == "jpg" || format == "jpeg")
            {
                // GDI+ defaults to a low JPEG quality; old photos deserve better.
                ImageCodecInfo jpeg = null;
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.MimeType == "image/jpeg") { jpeg = c; break; }
                if (jpeg != null)
                {
                    using (EncoderParameters ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                        bmp.Save(path, jpeg, ep);
                        return;
                    }
                }
            }
            bmp.Save(path, fmt);
        }
    }

    private static void JpegSize(byte[] b, out int width, out int height, out int comps)
    {
        width = height = comps = 0;
        int i = 2;
        while (i < b.Length - 8)
        {
            if (b[i] != 0xFF) { i++; continue; }
            int m = b[i + 1];
            if (m == 0xD8 || m == 0x01 || (m >= 0xD0 && m <= 0xD7)) { i += 2; continue; }
            if (i + 4 > b.Length) break;
            int len = (b[i + 2] << 8) + b[i + 3];
            if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
            {
                height = (b[i + 5] << 8) + b[i + 6];
                width = (b[i + 7] << 8) + b[i + 8];
                comps = b[i + 9];
                return;
            }
            i += 2 + len;
        }
        throw new IOException("Not a valid JPEG (SOF not found)");
    }

    // Build a PDF where every page is one JPEG (DCTDecode, no re-encoding).
    public static void SavePdf(string path, IList<string> jpegs, int dpi)
    {
        List<byte[]> chunks = new List<byte[]>();
        List<int> pageIds = new List<int>();
        int nextId = 3;
        foreach (string jp in jpegs)
        {
            byte[] jb = File.ReadAllBytes(jp);
            int w, h, comps;
            JpegSize(jb, out w, out h, out comps);
            double wp = Math.Round((double)w / dpi * 72, 2);
            double hp = Math.Round((double)h / dpi * 72, 2);
            int pageId = nextId++, imgId = nextId++, contId = nextId++;
            pageIds.Add(pageId);
            string head = pageId + " 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 " +
                          wp.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " +
                          hp.ToString(System.Globalization.CultureInfo.InvariantCulture) + "] " +
                          "/Resources << /XObject << /Im" + pageId + " " + imgId + " 0 R >> >> /Contents " + contId + " 0 R >> endobj\n";
            chunks.Add(Encoding.ASCII.GetBytes(head));
            string cs = comps == 1 ? "/DeviceGray" : (comps == 4 ? "/DeviceCMYK" : "/DeviceRGB");
            string extra = comps == 4 ? " /Decode [1 0 1 0 1 0 1 0]" : "";
            string ih = imgId + " 0 obj << /Type /XObject /Subtype /Image /Width " + w + " /Height " + h +
                        " /ColorSpace " + cs + " /BitsPerComponent 8 /Filter /DCTDecode" + extra +
                        " /Length " + jb.Length + " >> stream\n";
            chunks.Add(Encoding.ASCII.GetBytes(ih));
            chunks.Add(jb);
            chunks.Add(Encoding.ASCII.GetBytes("\nendstream endobj\n"));
            string content = "q " + wp.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 0 0 " +
                             hp.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 0 0 cm /Im" + pageId + " Do Q";
            chunks.Add(Encoding.ASCII.GetBytes(contId + " 0 obj << /Length " + content.Length + " >> stream\n" + content + "\nendstream endobj\n"));
        }

        string kids = "";
        foreach (int id in pageIds) kids += id + " 0 R ";
        MemoryStream ms = new MemoryStream();
        Dictionary<int, long> offsets = new Dictionary<int, long>();
        WriteAscii(ms, "%PDF-1.4\n");
        offsets[1] = ms.Length;
        WriteAscii(ms, "1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n");
        offsets[2] = ms.Length;
        WriteAscii(ms, "2 0 obj << /Type /Pages /Kids [" + kids.TrimEnd() + "] /Count " + pageIds.Count + " >> endobj\n");
        int cur = 3;
        foreach (byte[] chunk in chunks)
        {
            if (!offsets.ContainsKey(cur)) offsets[cur] = ms.Length;
            ms.Write(chunk, 0, chunk.Length);
            string tail = Encoding.ASCII.GetString(chunk, Math.Max(0, chunk.Length - 12), Math.Min(12, chunk.Length));
            if (tail.Contains("endobj")) cur++;
        }
        long xref = ms.Length;
        int total = cur;
        WriteAscii(ms, "xref\n0 " + total + "\n");
        WriteAscii(ms, "0000000000 65535 f \n");
        for (int k = 1; k < total; k++)
        {
            long off = offsets.ContainsKey(k) ? offsets[k] : 0;
            WriteAscii(ms, off.ToString("D10") + " 00000 n \n");
        }
        WriteAscii(ms, "trailer << /Size " + total + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF");
        File.WriteAllBytes(path, ms.ToArray());
    }

    private static void WriteAscii(Stream s, string text)
    {
        byte[] b = Encoding.ASCII.GetBytes(text);
        s.Write(b, 0, b.Length);
    }
}
