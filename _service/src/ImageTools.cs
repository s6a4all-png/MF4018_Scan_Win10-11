using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class ImageTools
{
    // Find a rectangle around the actual object, ignoring a mostly-white
    // background. Good enough for old photos and a straight-lying business
    // card. It does NOT do perspective correction for strongly skewed cards.
    public static Rectangle AutoCrop(ScanImage img, int threshold)
    {
        if (img == null || img.Width <= 0 || img.Height <= 0)
            return Rectangle.Empty;
        if (threshold <= 0) threshold = 235;

        int w = img.Width, h = img.Height, ch = img.Channels;
        int stepX = Math.Max(1, w / 320);
        int stepY = Math.Max(1, h / 320);

        int minX = w, minY = h, maxX = -1, maxY = -1;
        int minCountX = Math.Max(2, h / stepY / 80);
        int minCountY = Math.Max(2, w / stepX / 80);

        int[] colCount = new int[w];
        int[] rowCount = new int[h];

        for (int y = 0; y < h; y += stepY)
        {
            int rowDark = 0;
            int p = y * w * ch;
            for (int x = 0; x < w; x += stepX)
            {
                int idx = p + x * ch;
                int lum = ch == 1 ? img.Pixels[idx] :
                    (img.Pixels[idx] + img.Pixels[idx + 1] + img.Pixels[idx + 2]) / 3;
                if (lum < threshold)
                {
                    colCount[x]++;
                    rowDark++;
                }
            }
            rowCount[y] = rowDark;
        }

        for (int x = 0; x < w; x++)
            if (colCount[x] >= minCountX) { if (x < minX) minX = x; if (x > maxX) maxX = x; }
        for (int y = 0; y < h; y++)
            if (rowCount[y] >= minCountY) { if (y < minY) minY = y; if (y > maxY) maxY = y; }

        if (maxX < minX || maxY < minY)
            return new Rectangle(0, 0, w, h);

        int mx = Math.Max(2, w * 2 / 100);
        int my = Math.Max(2, h * 2 / 100);
        minX = Math.Max(0, minX - mx);
        minY = Math.Max(0, minY - my);
        maxX = Math.Min(w - 1, maxX + mx);
        maxY = Math.Min(h - 1, maxY + my);

        Rectangle r = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
        if (r.Width < w / 10 || r.Height < h / 10)
            return new Rectangle(0, 0, w, h);
        return r;
    }

    public static ScanImage Crop(ScanImage src, Rectangle r)
    {
        if (src == null || r.Width <= 0 || r.Height <= 0)
            return src;
        r.X = Math.Max(0, Math.Min(r.X, src.Width - 1));
        r.Y = Math.Max(0, Math.Min(r.Y, src.Height - 1));
        r.Width = Math.Min(r.Width, src.Width - r.X);
        r.Height = Math.Min(r.Height, src.Height - r.Y);

        byte[] dst = new byte[r.Width * r.Height * src.Channels];
        for (int y = 0; y < r.Height; y++)
        {
            int srcOff = ((r.Y + y) * src.Width + r.X) * src.Channels;
            Array.Copy(src.Pixels, srcOff, dst, y * r.Width * src.Channels,
                r.Width * src.Channels);
        }
        return new ScanImage
        {
            Width = r.Width,
            Height = r.Height,
            Channels = src.Channels,
            Pixels = dst
        };
    }

    public static Bitmap ToBitmap(ScanImage img)
    {
        if (img == null) throw new ArgumentNullException("img");
        Bitmap bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb);
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, img.Width, img.Height),
            ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = data.Stride;
            byte[] row = new byte[img.Width * 3];
            long basePtr = data.Scan0.ToInt64();
            for (int y = 0; y < img.Height; y++)
            {
                int p = y * img.Width * img.Channels;
                for (int x = 0; x < img.Width; x++)
                {
                    int s = p + x * img.Channels;
                    byte rr, gg, bb;
                    if (img.Channels == 1)
                    {
                        rr = gg = bb = img.Pixels[s];
                    }
                    else
                    {
                        rr = img.Pixels[s];
                        gg = img.Pixels[s + 1];
                        bb = img.Pixels[s + 2];
                    }
                    row[x * 3] = bb;
                    row[x * 3 + 1] = gg;
                    row[x * 3 + 2] = rr;
                }
                Marshal.Copy(row, 0, new IntPtr(basePtr + (long)y * stride), row.Length);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }
}
