using System.Runtime.InteropServices;

namespace Krypt.Services;

public sealed class GpuSampler : IDisposable
{
    private const uint FormatDouble = 0x00000200;
    private const uint MoreData = 0x800007D2;

    private IntPtr _query;
    private IntPtr _counter;
    private readonly bool _open;

    public GpuSampler()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out IntPtr query) != 0)
        {
            return;
        }

        if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out IntPtr counter) != 0)
        {
            PdhCloseQuery(query);
            return;
        }

        _query = query;
        _counter = counter;
        _open = true;

        PdhCollectQueryData(_query);
    }

    public bool Available => _open;

    public bool Read(IDictionary<int, double> into, out double total)
    {
        total = 0;

        if (!_open || PdhCollectQueryData(_query) != 0)
        {
            return false;
        }

        uint size = 0;
        uint count = 0;

        uint status = PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out count, IntPtr.Zero);
        if (status != MoreData)
        {
            return status == 0 && count == 0;
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)size);

        try
        {
            status = PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out count, buffer);
            if (status != 0)
            {
                return false;
            }

            int stride = Marshal.SizeOf<CounterItem>();

            for (int i = 0; i < count; i++)
            {
                CounterItem item = Marshal.PtrToStructure<CounterItem>(IntPtr.Add(buffer, i * stride));
                string? name = Marshal.PtrToStringUni(item.Name);

                if (name == null || !name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int pid = PidIn(name);
                if (pid <= 0 || double.IsNaN(item.Value) || item.Value <= 0)
                {
                    continue;
                }

                into.TryGetValue(pid, out double current);
                into[pid] = current + item.Value;
                total += item.Value;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return true;
    }

    private static int PidIn(string name)
    {
        const string marker = "pid_";

        int start = name.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return 0;
        }

        start += marker.Length;
        int end = name.IndexOf('_', start);
        if (end < 0)
        {
            return 0;
        }

        return int.TryParse(name.AsSpan(start, end - start), out int pid) ? pid : 0;
    }

    public void Dispose()
    {
        if (_open)
        {
            PdhCloseQuery(_query);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public IntPtr Name;
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
