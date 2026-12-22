using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// One-time, fully automatic scanner setup for a clean Windows 10/11:
// downloads the official signed Canon package, extracts the scanner INF/CAT/CAB
// and asks the elevated helper to bind usbscan.sys through pnputil.
internal static class DriverSetup
{
    public static void Ensure(ScannerModel model, Action<int, string> report)
    {
        if (ScannerDevice.UsbscanPresent()) return;

        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MF4018_Scan", "driver_cache");
        Directory.CreateDirectory(cacheDir);
        string package = Path.Combine(cacheDir, model.PackageFileName);

        bool downloaded = false;
        if (!(File.Exists(package) && HashMatches(package, model.PackageSha256)))
        {
            Exception last = null;
            foreach (string url in model.PackageUrls)
            {
                try
                {
                    report(2, "Скачиваем драйвер Canon (" + model.PackageSizeText + ")...");
                    Download(url, package, report);
                    if (HashMatches(package, model.PackageSha256)) { last = null; downloaded = true; break; }
                    last = new InvalidDataException("Файл не совпал с проверенной копией Canon");
                    TryDelete(package);
                }
                catch (Exception ex)
                {
                    last = ex;
                    TryDelete(package);
                }
            }
            if (last != null)
            {
                if (File.Exists(package)) throw new InvalidDataException(
                    "Скачанный файл драйвера не совпал с проверенным.\n" +
                    "Проверьте интернет и нажмите «СКАНИРОВАТЬ» ещё раз.");
                throw new Exception(
                    "Не удалось скачать драйвер Canon.\n" +
                    "Проверьте подключение к интернету и нажмите «СКАНИРОВАТЬ» ещё раз.\n\n" +
                    "Подробность: " + last.Message);
            }
        }

        report(52, downloaded ? "Драйвер Canon скачан и проверен." : "Драйвер Canon уже скачан и проверен.");
        report(58, "Распаковываем драйвер сканера...");
        string work = Path.Combine(Path.GetTempPath(),
            "MF4018_Scan_setup_" + Process.GetCurrentProcess().Id);
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            ExtractFiles(package, work, model.InfName, model.CatName, "scan.cab");
            string inf = Path.Combine(work, model.InfName);

            // Setup takes tens of seconds with no percentage available; keep the
            // status line and marquee moving so the window never looks frozen.
            report(-1, "Сейчас Windows запросит разрешение — нажмите «Да» в окне.");
            RunHelper(inf, model, report);

            report(-1, "Драйвер установлен. Ждём, пока Windows покажет сканер...");
            bool ok = false;
            for (int i = 0; i < 24; i++)
            {
                if (ScannerDevice.UsbscanPresent()) { ok = true; break; }
                if (i % 2 == 0) report(-1, "Ждём, пока Windows покажет сканер...");
                Thread.Sleep(500);
            }
            if (!ok)
                throw new Exception(
                    "Драйвер установлен, но Windows ещё не показала сканер.\n\n" +
                    "Подождите несколько секунд, при необходимости переподключите USB-кабель МФУ и нажмите «СКАНИРОВАТЬ» ещё раз.");
            report(100, "Сканер настроен! Запускаем сканирование...");
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch { }
        }
    }

    private static void Download(string url, string destination, Action<int, string> report)
    {
        string temp = destination + ".part";
        TryDelete(temp);
        Exception error = null;
        ManualResetEvent done = new ManualResetEvent(false);
        int lastPct = -1;
        using (WebClient wc = new WebClient())
        {
            wc.Headers[HttpRequestHeader.UserAgent] = "MF4018_Scan/1.1";
            wc.DownloadProgressChanged += delegate(object sender, DownloadProgressChangedEventArgs e)
            {
                int downloadPct = 0;
                int barPct = 5;
                if (e.TotalBytesToReceive > 0)
                {
                    downloadPct = (int)((long)e.BytesReceived * 100 / e.TotalBytesToReceive);
                    if (downloadPct > 100) downloadPct = 100;
                    barPct = 5 + downloadPct * 45 / 100;
                }
                if (downloadPct == lastPct) return;
                lastPct = downloadPct;
                report(barPct, "Скачиваем драйвер Canon... " + downloadPct + "%");
            };
            wc.DownloadFileCompleted += delegate(object sender, AsyncCompletedEventArgs e)
            {
                if (e.Error != null) error = e.Error;
                done.Set();
            };
            wc.DownloadFileAsync(new Uri(url), temp);
            if (!done.WaitOne(300000))
            {
                try { wc.CancelAsync(); } catch { }
                throw new IOException("Слишком долго скачивается драйвер (нет ответа от сайта Canon).");
            }
        }
        if (error != null) throw error;
        if (!File.Exists(temp)) throw new IOException("Файл драйвера не был скачан.");
        if (File.Exists(destination)) File.Delete(destination);
        File.Move(temp, destination);
    }

    private static bool HashMatches(string path, string expected)
    {
        try
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return string.Equals(sb.ToString(), expected, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { return false; }
    }

    private static void ExtractFiles(string package, string workDir, params string[] names)
    {
        using (ZipArchive zip = ZipFile.OpenRead(package))
        {
            foreach (string name in names)
            {
                string wanted = "x64/driver/" + name.ToLowerInvariant();
                ZipArchiveEntry found = null;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string full = entry.FullName.Replace('\\', '/').ToLowerInvariant();
                    if (full == wanted) { found = entry; break; }
                }
                if (found == null)
                    throw new InvalidDataException(
                        "В скачанном пакете Canon нет файла " + name + ".");
                found.ExtractToFile(Path.Combine(workDir, name), true);
            }
        }
    }

    private static void RunHelper(string infPath, ScannerModel model, Action<int, string> report)
    {
        string helper = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "_service", "UsbResetHelper.exe");
        if (!File.Exists(helper))
            throw new Exception(
                "Не найден служебный файл _service\\UsbResetHelper.exe.\n" +
                "Распакуйте архив с программой целиком, вместе с папкой _service.");

        string log = Path.Combine(Path.GetDirectoryName(helper), "setup_log.txt");
        TryDelete(log);

        ProcessStartInfo psi = new ProcessStartInfo(helper);
        psi.Arguments = "--install-driver \"" + infPath + "\"";
        psi.UseShellExecute = true;
        psi.Verb = "runas";
        psi.WindowStyle = ProcessWindowStyle.Normal;

        Process p;
        try
        {
            p = Process.Start(psi);
        }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223)
                throw new Exception(
                    "Настройка отменена в окне Windows.\n\n" +
                    "Нажмите «СКАНИРОВАТЬ» ещё раз и в появившемся запросе нажмите «Да».");
            throw new Exception("Не удалось запустить настройку сканера.\n" + ex.Message);
        }
        if (p == null) throw new Exception("Не удалось запустить настройку сканера.");
        report(-1, "Идёт установка драйвера сканера... Пожалуйста, подождите.");
        WaitWithProgress(p, report);

        string logText = "";
        try { if (File.Exists(log)) logText = File.ReadAllText(log, Encoding.UTF8); }
        catch { }

        if (logText.Contains("Установка драйвера: OK") && p.ExitCode == 0) return;

        string detail = "";
        if (logText.Length > 0)
        {
            string[] lines = logText.Replace("\r", "").Split('\n');
            StringBuilder tail = new StringBuilder();
            int from = Math.Max(0, lines.Length - 5);
            for (int i = from; i < lines.Length; i++)
                if (lines[i].Trim().Length > 0) tail.AppendLine(lines[i].Trim());
            detail = "\n\n" + tail.ToString().Trim();
        }
        throw new Exception(
            "Windows не смогла автоматически установить драйвер сканера.\n\n" +
            "Попробуйте ещё раз. Если не получится — установите официальный драйвер Canon " +
            model.DisplayName + " вручную из пакета на сайте Canon." + detail);
    }

    // Polls the elevated helper while reporting elapsed seconds and an
    // indeterminate "working" signal (-1), so the GUI never looks frozen.
    private static void WaitWithProgress(Process p, Action<int, string> report)
    {
        Stopwatch watch = Stopwatch.StartNew();
        int lastSecond = 0;
        while (!p.WaitForExit(250))
        {
            if (watch.ElapsedMilliseconds >= 240000)
            {
                try { p.Kill(); } catch { }
                throw new Exception("Настройка сканера заняла слишком много времени (больше 4 минут).");
            }
            int second = (int)watch.Elapsed.TotalSeconds;
            if (second != lastSecond)
            {
                lastSecond = second;
                report(-1, second < 5
                    ? "Идёт установка драйвера сканера... " + second + " с. Пожалуйста, подождите."
                    : "Идёт установка драйвера сканера... " + second + " с. Обычно это занимает меньше минуты.");
            }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
