using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Known Canon imageCLASS models and discovery of their USB scanner interface.
internal sealed class ScannerModel
{
    public readonly int Pid;
    public readonly string DisplayName;
    public readonly string InfName;
    public readonly string CatName;
    public readonly string PackageFileName;
    public readonly string PackageSha256;
    public readonly string[] PackageUrls;
    public readonly string PackageSizeText;

    private ScannerModel(int pid, string displayName, string infName, string catName,
        string packageFileName, string packageSha256, string[] packageUrls, string packageSizeText)
    {
        Pid = pid;
        DisplayName = displayName;
        InfName = infName;
        CatName = catName;
        PackageFileName = packageFileName;
        PackageSha256 = packageSha256;
        PackageUrls = packageUrls;
        PackageSizeText = packageSizeText;
    }

    // Official Canon driver packages: signed INF + catalog + scan.cab.
    // The hash is verified before the package is unpacked and passed to pnputil.
    private static readonly ScannerModel[] All = new ScannerModel[]
    {
        new ScannerModel(
            0x26B4,
            "Canon MF4018 / MF4010",
            "MF31SCN.INF",
            "MF31SCN.CAT",
            "MF4010_MFDrivers_W64_uk_EN.exe",
            "C5E0C5800DE336A886D3A00666C6FE63349F806C56D4C5760C7CCFC2914A89AA",
            new string[]
            {
                "https://gdlp01.c-wss.com/gds/5/0100004725/03/MF4010_MFDrivers_W64_uk_EN.exe"
            },
            "около 11 МБ"),

        new ScannerModel(
            0x26EE,
            "Canon MF4320-4350",
            "MF34SCN.INF",
            "mf34scn.cat",
            "MF4320MFDriversV230W64ukEN.exe",
            "E8408BA52503D5073734CE9D5ECCC32362AE89F521450069B9A6F1A8ECFD5E51",
            new string[]
            {
                "https://gdlp01.c-wss.com/gds/1/0100001621/05/MF4320MFDriversV230W64ukEN.exe",
                "https://pdisp01.c-wss.com/gdl/WWUFORedirectTarget.do?id=MDEwMDAwMTYyMTA1&cmp=ACB&lang=EN"
            },
            "около 27 МБ")
    };

    public static ScannerModel Find(int pid)
    {
        foreach (ScannerModel m in All)
            if (m.Pid == pid) return m;
        return null;
    }
}

internal sealed class ScannerUsbDevice
{
    public int Pid;
    public string InstanceId;
}

internal static class ScannerDevice
{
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
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec,
        uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    // Finds the scanner USB interface (MI_00) of any connected Canon MFP.
    public static ScannerUsbDevice Find()
    {
        IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (set == new IntPtr(-1)) return null;
        try
        {
            SP_DEVINFO_DATA data = new SP_DEVINFO_DATA();
            data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                StringBuilder sb = new StringBuilder(512);
                uint required;
                if (!SetupDiGetDeviceInstanceId(set, ref data, sb, (uint)sb.Capacity, out required))
                    continue;
                string id = sb.ToString();
                if (id.IndexOf("VID_04A9", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (id.IndexOf("&MI_00", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                int pid = ParsePid(id);
                if (pid == 0) continue;
                ScannerUsbDevice dev = new ScannerUsbDevice();
                dev.Pid = pid;
                dev.InstanceId = id;
                return dev;
            }
            return null;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static int ParsePid(string id)
    {
        Match m = Regex.Match(id, @"PID_([0-9A-Fa-f]{4})");
        if (!m.Success) return 0;
        int value;
        if (!int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value)) return 0;
        return value;
    }

    // 0 = device is ready, 1 = \\.\Usbscan0 does not exist (driver not bound),
    // 2 = exists or is busy with another program.
    public static int CheckUsbscan()
    {
        IntPtr h = CreateFile(@"\\.\Usbscan0", GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h != new IntPtr(-1))
        {
            CloseHandle(h);
            return 0;
        }
        int err = Marshal.GetLastWin32Error();
        if (err == 2 || err == 3) return 1;
        return 2;
    }

    public static bool UsbscanPresent()
    {
        return CheckUsbscan() != 1;
    }
}
