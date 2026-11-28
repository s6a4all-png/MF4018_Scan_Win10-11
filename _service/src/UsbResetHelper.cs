using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Elevated one-shot helper: restarts ONLY the scanner USB interface of
// Canon MF4010/MF4018 (MI_00). The printer interface (MI_01), Photoshop and
// every other program are left alone. No reboot, no unplugging the cable.
internal static class UsbResetHelper
{
    private const uint CR_SUCCESS = 0;
    private const uint DIGCF_PRESENT = 0x2;
    private static Guid ImageClass = new Guid("6bdd1fc6-810f-11d0-bec7-08002be2092f");
    private const string ScannerPrefix = @"USB\VID_04A9&PID_26B4&MI_00";

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator,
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

    private static void Log(StreamWriter w, string s)
    {
        w.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + s);
    }

    private static void Main()
    {
        string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usb_reset_log.txt");
        using (StreamWriter w = new StreamWriter(logPath, false, Encoding.UTF8))
        {
            try
            {
                IntPtr set = SetupDiGetClassDevs(ref ImageClass, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT);
                if (set == new IntPtr(-1))
                {
                    Log(w, "Не удалось получить список сканеров");
                    return;
                }
                try
                {
                    SP_DEVINFO_DATA d = new SP_DEVINFO_DATA();
                    d.cbSize = (uint)Marshal.SizeOf(d);
                    bool found = false;
                    for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
                    {
                        StringBuilder sb = new StringBuilder(512);
                        uint required;
                        if (!SetupDiGetDeviceInstanceId(set, ref d, sb, (uint)sb.Capacity, out required))
                            continue;
                        string id = sb.ToString();
                        if (!id.StartsWith(ScannerPrefix, StringComparison.OrdinalIgnoreCase))
                            continue;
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
                    if (!found) Log(w, "Сканер Canon MF4010 не найден");
                }
                finally { SetupDiDestroyDeviceInfoList(set); }
            }
            catch (Exception ex)
            {
                Log(w, "Ошибка: " + ex.Message);
            }
        }
    }
}
