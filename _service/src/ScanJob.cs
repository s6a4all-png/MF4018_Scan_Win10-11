using System;
using System.Drawing;
using System.IO;

// Shared scan logic used by both the simple GUI and the advanced console tool.
internal sealed class ScanSettings
{
    public int Dpi = 300;
    public bool Color = true;
    public bool BlackWhite = false;
    public string Format = "pdf";
    public string OutputDir;
    public string BaseName;
    public bool AutoCrop = false;
    public Rectangle Crop = Rectangle.Empty;
}

internal static class ScanJob
{
    public static ScanImage Capture(ScanSettings s, Action<int> progress)
    {
        if (s == null) throw new ArgumentNullException("s");

        using (UsbScanTransport transport = new UsbScanTransport(@"\\.\Usbscan0"))
        {
            PixmaIclass scanner = new PixmaIclass(transport, s.Dpi, s.Color);
            ScanImage img = scanner.Scan(progress);

            if (s.BlackWhite)
            {
                for (int i = 0; i < img.Pixels.Length; i++)
                    img.Pixels[i] = img.Pixels[i] < 160 ? (byte)0 : (byte)255;
            }

            if (s.AutoCrop)
                img = ImageTools.Crop(img, ImageTools.AutoCrop(img, 235));
            else if (!s.Crop.IsEmpty)
                img = ImageTools.Crop(img, s.Crop);

            return img;
        }
    }

    public static string Run(ScanSettings s, Action<int> progress)
    {
        if (string.IsNullOrEmpty(s.OutputDir))
            s.OutputDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        if (!Directory.Exists(s.OutputDir)) Directory.CreateDirectory(s.OutputDir);
        if (string.IsNullOrEmpty(s.BaseName))
            s.BaseName = "scan_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");

        string format = (s.Format ?? "pdf").ToLowerInvariant();
        ScanImage img = Capture(s, progress);

        string path = Path.Combine(s.OutputDir, s.BaseName + "." + format);
        if (format == "pdf")
        {
            // Temporary JPEG is embedded into PDF and then removed, so the
            // user sees exactly one file in the folder.
            string tempJpg = Path.Combine(s.OutputDir, s.BaseName + ".tmp.jpg");
            ImageOutput.SaveImage(tempJpg, img.Pixels, img.Width, img.Height,
                img.Width * img.Channels, "jpg");
            try
            {
                ImageOutput.SavePdf(path, new[] { tempJpg }, s.Dpi);
            }
            finally
            {
                try { if (File.Exists(tempJpg)) File.Delete(tempJpg); }
                catch { }
            }
        }
        else
        {
            ImageOutput.SaveImage(path, img.Pixels, img.Width, img.Height,
                img.Width * img.Channels, format);
        }
        return path;
    }
}
