using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Elevated one-shot helper for Canon imageCLASS USB scanners:
//   UsbResetHelper.exe                      - restart only the scanner interface (MI_00)
//   UsbResetHelper.exe --install-driver INF - install the signed Canon scanner INF
// The printer interface (MI_01), other programs and the rest of the PC are untouched.
internal static class UsbResetHelper
{
    private const uint CR_SUCCESS = 0;
    private const uint DIGCF_PRESENT = 0x2;
    private const uint DIGCF_ALLCLASSES = 0x4;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, IntPtr enumerator,
        IntPtr parent, uint flags);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data,
        StringBuilder buffer, uint size, out uint required);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNode(out uint devInst, string instanceId, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Disable_DevNode(uint devInst, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Enable_DevNode(uint devInst, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec,
        uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private static void Log(StreamWriter w, string s)
    {
        w.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + s);
    }

    // Canon imageCLASS scanner interface: USB\VID_04A9&PID_xxxx&MI_00
    private static bool IsScannerInstance(string id)
    {
        return id.StartsWith(@"USB\VID_04A9&PID_", StringComparison.OrdinalIgnoreCase) &&
               id.IndexOf("&MI_00", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static int Main(string[] args)
    {
        bool install = args.Length >= 2 &&
            string.Equals(args[0], "--install-driver", StringComparison.OrdinalIgnoreCase);
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string logPath = Path.Combine(baseDir, install ? "setup_log.txt" : "usb_reset_log.txt");
        using (StreamWriter w = new StreamWriter(logPath, false, Encoding.UTF8))
        {
            w.AutoFlush = true;
            try
            {
                if (install) return InstallDriver(w, args[1]);
                return ResetScanner(w);
            }
            catch (Exception ex)
            {
                Log(w, (install ? "Установка драйвера: FAIL (" : "Ошибка: ") + ex.Message + ")");
                return 1;
            }
        }
    }

    private static int ResetScanner(StreamWriter w)
    {
        IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (set == new IntPtr(-1))
        {
            Log(w, "Не удалось получить список устройств");
            return 1;
        }
        bool found = false;
        try
        {
            SP_DEVINFO_DATA d = new SP_DEVINFO_DATA();
            d.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
            {
                StringBuilder sb = new StringBuilder(512);
                uint required;
                if (!SetupDiGetDeviceInstanceId(set, ref d, sb, (uint)sb.Capacity, out required))
                    continue;
                string id = sb.ToString();
                if (!IsScannerInstance(id)) continue;
                found = true;
                Log(w, "Сканер: " + id);

                uint dev;
                uint cr = CM_Locate_DevNode(out dev, id, 0);
                if (cr != CR_SUCCESS)
                {
                    Log(w, "Не найден узел устройства, CR=" + cr.ToString("X8"));
                    continue;
                }
                cr = CM_Disable_DevNode(dev, 0);
                Log(w, "Отключение сканера: CR=" + cr.ToString("X8"));
                Thread.Sleep(1500);
                cr = CM_Enable_DevNode(dev, 0);
                Log(w, "Включение сканера: CR=" + cr.ToString("X8"));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }

        if (!found)
        {
            Log(w, "Сканер Canon не найден");
            return 1;
        }
        return 0;
    }

    private static int InstallDriver(StreamWriter w, string infPath)
    {
        if (!File.Exists(infPath))
        {
            Log(w, "Установка драйвера: FAIL (нет файла " + infPath + ")");
            return 1;
        }
        Log(w, "Установка драйвера: " + infPath);
        string pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
        string output;
        int code = RunProcess(pnputil, "/add-driver \"" + infPath + "\" /install", out output);
        Log(w, "pnputil /add-driver /install: код " + code);
        LogLines(w, output);

        RunProcess(pnputil, "/scan-devices", out output);
        bool ok = WaitUsbscan(6000);
        if (!ok)
        {
            Log(w, "Сканер пока не виден, перезапускаем устройство...");
            ResetScanner(w);
            ok = WaitUsbscan(12000);
        }
        if (!ok)
        {
            Log(w, "Установка драйвера: FAIL (Usbscan0 не появился)");
            return 1;
        }
        Log(w, "Установка драйвера: OK");
        return 0;
    }

    private static bool UsbscanPresent()
    {
        IntPtr h = CreateFile(@"\\.\Usbscan0", GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) return false;
        CloseHandle(h);
        return true;
    }

    private static bool WaitUsbscan(int milliseconds)
    {
        DateTime end = DateTime.Now.AddMilliseconds(milliseconds);
        do
        {
            if (UsbscanPresent()) return true;
            Thread.Sleep(500);
        } while (DateTime.Now < end);
        return false;
    }

    private static int RunProcess(string file, string arguments, out string output)
    {
        ProcessStartInfo psi = new ProcessStartInfo(file, arguments);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        using (Process p = Process.Start(psi))
        {
            string so = p.StandardOutput.ReadToEnd();
            string se = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(120000))
            {
                try { p.Kill(); } catch { }
                output = so + "\n" + se;
                return -1;
            }
            output = so + (se.Length > 0 ? "\n" + se : "");
            return p.ExitCode;
        }
    }

    private static void LogLines(StreamWriter w, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        string[] lines = text.Replace("\r", "").Split('\n');
        int count = 0;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            Log(w, "  " + line);
            if (++count >= 30) break;
        }
    }
}
