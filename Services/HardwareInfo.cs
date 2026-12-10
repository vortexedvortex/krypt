using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Krypt.Services;

public static class HardwareInfo
{
    private static string? _cpuName;
    private static string? _gpuName;
    private static string? _ramConfig;

    public static string? CpuOverride { get; set; }
    public static string? GpuOverride { get; set; }
    public static string? RamOverride { get; set; }

    public static string CpuName =>
        !string.IsNullOrWhiteSpace(CpuOverride) ? CpuOverride : _cpuName ??= ReadCpuName();

    public static string GpuName =>
        !string.IsNullOrWhiteSpace(GpuOverride) ? GpuOverride : _gpuName ??= ReadGpuName();

    public static string RamConfig =>
        !string.IsNullOrWhiteSpace(RamOverride) ? RamOverride : _ramConfig ??= ReadRamConfig();

    private static string ReadCpuName()
    {
        try
        {
            object? raw = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null);
            string name = Clean(raw as string ?? "");
            if (name.Length > 0)
            {
                return name;
            }
        }
        catch
        {
        }

        return "CPU";
    }

    private static string ReadGpuName()
    {
        const string classKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        try
        {
            using RegistryKey? root = Registry.LocalMachine.OpenSubKey(classKey);
            if (root != null)
            {
                string best = "";
                long bestMemory = -1;

                foreach (string subName in root.GetSubKeyNames().OrderBy(x => x, StringComparer.Ordinal))
                {
                    try
                    {
                        using RegistryKey? sub = root.OpenSubKey(subName);
                        string name = Clean(sub?.GetValue("DriverDesc") as string ?? "");
                        if (name.Length == 0 ||
                            name.Contains("Basic", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        long memory = sub?.GetValue("HardwareInformation.qwMemorySize") is long m ? m : 0;
                        if (memory > bestMemory)
                        {
                            best = name;
                            bestMemory = memory;
                        }
                    }
                    catch
                    {
                    }
                }

                if (best.Length > 0)
                {
                    return best;
                }
            }
        }
        catch
        {
        }

        return "GPU";
    }

    private static string ReadRamConfig()
    {
        long totalBytes = TotalMemoryBytes();
        long stickBytes = 0;
        int sticks = 0;
        int speed = 0;

        try
        {
            (sticks, stickBytes, speed) = ReadSmbiosMemory();
        }
        catch
        {
        }

        double totalGb = sticks > 0 && stickBytes > 0
            ? stickBytes * sticks / (1024.0 * 1024 * 1024)
            : totalBytes / (1024.0 * 1024 * 1024);
        string text = $"{totalGb:0} GB RAM";

        if (sticks > 1 && stickBytes > 0)
        {
            double perStick = stickBytes / (1024.0 * 1024 * 1024);
            text += $" ({sticks}x{perStick:0} GB)";
        }

        if (speed > 0)
        {
            text += $", {speed} MT/s";
        }

        return text;
    }

    private static string Clean(string name)
    {
        foreach (string tail in new[] { " with Radeon Graphics", " with AMD Radeon Graphics" })
        {
            int at = name.IndexOf(tail, StringComparison.OrdinalIgnoreCase);
            if (at > 0)
            {
                name = name[..at];
            }
        }

        string cleaned = name
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(C)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("®", "")
            .Replace("™", "");
        return string.Join(" ", cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();
    }

    private static long TotalMemoryBytes()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.TotalPhys : 0;
    }

    private static (int Sticks, long StickBytes, int Speed) ReadSmbiosMemory()
    {
        uint size = GetSystemFirmwareTable(0x52534D42, 0, IntPtr.Zero, 0);
        if (size == 0)
        {
            return (0, 0, 0);
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetSystemFirmwareTable(0x52534D42, 0, buffer, size) != size)
            {
                return (0, 0, 0);
            }

            byte[] data = new byte[size];
            Marshal.Copy(buffer, data, 0, (int)size);

            foreach (int start in new[] { 12, 10, 8 })
            {
                var result = ParseType17(data, start);
                if (result.Sticks > 0)
                {
                    return result;
                }
            }

            return (0, 0, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static (int Sticks, long StickBytes, int Speed) ParseType17(byte[] data, int start)
    {
        int sticks = 0;
        long stickBytes = 0;
        int speed = 0;
        int pos = start;

        while (pos + 4 < data.Length)
        {
            int type = data[pos];
            int length = data[pos + 1];
            if (length < 4 || pos + length > data.Length)
            {
                break;
            }

            if (type == 17 && length >= 0x16)
            {
                int rawSize = data[pos + 12] | (data[pos + 13] << 8);
                long bytes = 0;
                if (rawSize == 0xFFFF && length >= 0x20)
                {
                    uint kb = BitConverter.ToUInt32(data, pos + 28);
                    bytes = (long)kb * 1024;
                }
                else if (rawSize != 0x7FFF && rawSize != 0)
                {
                    bytes = (rawSize & 0x8000) != 0
                        ? (long)(rawSize & 0x7FFF) * 1024 * 1024 * 1024
                        : (long)rawSize * 1024 * 1024;
                }

                int mtSpeed = data[pos + 21] | (data[pos + 22] << 8);
                int configured = length >= 0x2C
                    ? data[pos + 44] | (data[pos + 45] << 8)
                    : 0;

                if (bytes > 0 && bytes <= 512L * 1024 * 1024 * 1024)
                {
                    sticks++;
                    stickBytes = bytes;
                    speed = configured > 0 ? configured : mtSpeed;
                }
            }

            int next = pos + length;
            while (next + 1 < data.Length && !(data[next] == 0 && data[next + 1] == 0))
            {
                next++;
            }

            pos = next + 2;
            if (type == 127)
            {
                break;
            }
        }

        return (sticks, stickBytes, speed);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint firmwareTableProviderSignature, uint firmwareTableId, IntPtr firmwareTableBuffer, uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong VirtualTotal;
        public ulong VirtualAvailable;
        public ulong ExtendedMemoryAvailable;
    }
}
