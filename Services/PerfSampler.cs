using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Krypt.Services;

public sealed record ClientStat(int Pid, double Cpu, long Memory, double Gpu, TimeSpan Uptime);

public sealed record MachineStats(
    IReadOnlyList<ClientStat> Clients,
    double Cpu,
    double Gpu,
    long ClientMemory,
    long SystemUsed,
    long SystemTotal,
    long KryptMemory,
    bool GpuAvailable);

public sealed class PerfSampler : IDisposable
{
    private const string ProcessName = "RobloxPlayerBeta";
    private const int CacheMs = 400;

    private readonly GpuSampler _gpu = new();
    private readonly Dictionary<int, Baseline> _baseline = new();
    private readonly object _gate = new();

    private MachineStats? _cached;
    private long _cachedAt;

    private sealed class Baseline
    {
        public TimeSpan Cpu;
        public DateTime At;
    }

    public MachineStats Sample()
    {
        lock (_gate)
        {
            long now = Environment.TickCount64;

            if (_cached != null && now - _cachedAt < CacheMs)
            {
                return _cached;
            }

            _cached = Read();
            _cachedAt = now;
            return _cached;
        }
    }

    private MachineStats Read()
    {
        DateTime at = DateTime.UtcNow;
        double cores = Environment.ProcessorCount;

        var gpu = new Dictionary<int, double>();
        bool gpuAvailable = _gpu.Read(gpu, out double gpuTotal);

        Process[] clients = Process.GetProcessesByName(ProcessName);
        Array.Sort(clients, (a, b) => a.Id.CompareTo(b.Id));

        var stats = new List<ClientStat>(clients.Length);
        var live = new HashSet<int>(clients.Length);
        long clientMemory = 0;

        foreach (Process client in clients)
        {
            int pid = client.Id;
            live.Add(pid);

            long memory = 0;
            double cpu = 0;
            TimeSpan uptime = TimeSpan.Zero;

            try
            {
                memory = client.WorkingSet64;
                TimeSpan total = client.TotalProcessorTime;

                if (_baseline.TryGetValue(pid, out Baseline? last))
                {
                    double wall = (at - last.At).TotalSeconds;

                    if (wall > 0.05)
                    {
                        double spent = (total - last.Cpu).TotalSeconds;
                        cpu = Math.Clamp(spent / wall / cores * 100, 0, 100);
                    }
                }

                _baseline[pid] = new Baseline { Cpu = total, At = at };

                DateTime started = client.StartTime.ToUniversalTime();
                uptime = at - started;
                if (uptime < TimeSpan.Zero)
                {
                    uptime = TimeSpan.Zero;
                }
            }
            catch
            {
            }

            gpu.TryGetValue(pid, out double load);

            clientMemory += memory;
            stats.Add(new ClientStat(pid, cpu, memory, Math.Clamp(load, 0, 100), uptime));
            client.Dispose();
        }

        foreach (int pid in _baseline.Keys.ToList())
        {
            if (!live.Contains(pid))
            {
                _baseline.Remove(pid);
            }
        }

        double cpuTotal = 0;
        foreach (ClientStat stat in stats)
        {
            cpuTotal += stat.Cpu;
        }

        Memory(out long usedBytes, out long totalBytes);

        return new MachineStats(
            stats,
            Math.Clamp(cpuTotal, 0, 100),
            Math.Clamp(gpuTotal, 0, 100),
            clientMemory,
            usedBytes,
            totalBytes,
            Process.GetCurrentProcess().WorkingSet64,
            gpuAvailable);
    }

    private static void Memory(out long used, out long total)
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };

        if (!GlobalMemoryStatusEx(ref status))
        {
            used = 0;
            total = 0;
            return;
        }

        total = (long)status.TotalPhys;
        used = (long)(status.TotalPhys - status.AvailPhys);
    }

    public void Dispose() => _gpu.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
