using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Krypt.Services;

public sealed class SingletonGuard : IDisposable
{
    private const string SingletonEvent = "\\ROBLOX_singletonEvent";
    private const string SingletonMutex = "\\ROBLOX_singletonMutex";

    private const uint ProcessDupHandle = 0x0040;

    private const uint DuplicateCloseSource = 0x0001;
    private const uint DuplicateSameAccess = 0x0002;

    private const int SystemExtendedHandleInformation = 64;
    private const int ObjectNameInformation = 1;

    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    private const uint PageReadWrite = 0x04;

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int needed);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryObject(IntPtr handle, int infoClass, IntPtr buffer, int length, out int needed);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(
        IntPtr sourceProcess, IntPtr sourceHandle, IntPtr targetProcess, out IntPtr targetHandle,
        uint access, bool inherit, uint options);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEventW(IntPtr attributes, bool manualReset, bool state, string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateMutexW(IntPtr attributes, bool owner, string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileMappingW(
        IntPtr file, IntPtr attributes, uint protect, uint high, uint low, string name);

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleEntry
    {
        public IntPtr Object;
        public IntPtr ProcessId;
        public IntPtr Handle;
        public uint Access;
        public ushort Generation;
        public ushort TypeIndex;
        public uint Attributes;
        public uint Reserved;
    }

    private readonly Snapshot _snapshot = new();
    private readonly object _probeGate = new();
    private Types? _types;
    private volatile bool _enabled;

    private bool _deniedReported;

    public event Action<string>? Note;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;

            if (value)
            {
                Task.Run(Prepare);
            }
        }
    }

    public string Status => _enabled ? "On" : "Off";

    public void Prepare()
    {
        if (_types != null)
        {
            return;
        }

        lock (_probeGate)
        {
            _types ??= ProbeTypes();
        }
    }

    public bool Clear(IReadOnlyCollection<int> pids, int budgetMs)
    {
        if (!_enabled || pids.Count == 0)
        {
            return false;
        }

        Stopwatch clock = Stopwatch.StartNew();

        while (clock.ElapsedMilliseconds < budgetMs)
        {
            Sweep(pids);
            Thread.Sleep(60);
        }

        return true;
    }

    public int Sweep(IReadOnlyCollection<int> pids)
    {
        if (!_enabled || pids.Count == 0)
        {
            return 0;
        }

        lock (_probeGate)
        {
            Prepare();

            if (_types is not Types types || !_snapshot.Refresh())
            {
                return 0;
            }

            int closed = 0;
            foreach (int pid in pids)
            {
                try
                {
                    closed += SweepProcess(pid, types);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }
            }

            return closed;
        }
    }

    private int SweepProcess(int pid, Types types)
    {
        IntPtr process = OpenProcess(ProcessDupHandle, false, pid);
        if (process == IntPtr.Zero)
        {
            if (!_deniedReported && Marshal.GetLastWin32Error() == 5)
            {
                _deniedReported = true;
                Note?.Invoke("Multi instance needs this launcher running as admin.");
            }

            return 0;
        }

        int closed = 0;

        try
        {
            int count = _snapshot.Count;
            int stride = _snapshot.Stride;

            for (int i = 0; i < count; i++)
            {
                HandleEntry entry = _snapshot.Read(i, stride);
                if (entry.ProcessId.ToInt64() != pid)
                {
                    continue;
                }

                if (entry.TypeIndex != types.Mutex && entry.TypeIndex != types.Event)
                {
                    continue;
                }

                IntPtr probe;
                if (!DuplicateHandle(process, entry.Handle, GetCurrentProcess(), out probe,
                        DuplicateSameAccess, false, 0))
                {
                    continue;
                }

                string? name = ReadName(probe);
                CloseHandle(probe);

                if (!IsSingletonLock(name))
                {
                    continue;
                }

                if (DuplicateHandle(process, entry.Handle, GetCurrentProcess(), out IntPtr discard,
                        DuplicateSameAccess, false, DuplicateCloseSource))
                {
                    CloseHandle(discard);
                    closed++;
                }
            }
        }
        finally
        {
            CloseHandle(process);
        }

        return closed;
    }

    private static bool IsSingletonLock(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return name.EndsWith(SingletonEvent, StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(SingletonMutex, StringComparison.OrdinalIgnoreCase);
    }

    private Types? ProbeTypes()
    {
        string tag = "KryptProbe_" + Environment.ProcessId + "_" + Environment.TickCount64;

        IntPtr probeEvent = CreateEventW(IntPtr.Zero, false, false, tag + "_e");
        IntPtr probeMutex = CreateMutexW(IntPtr.Zero, false, tag + "_m");
        IntPtr probeSection = CreateFileMappingW(
            new IntPtr(-1), IntPtr.Zero, PageReadWrite, 0, 4096, tag + "_s");

        try
        {
            if (!_snapshot.Refresh())
            {
                return null;
            }

            ushort eventIndex = _snapshot.TypeOf(Environment.ProcessId, probeEvent);
            ushort mutexIndex = _snapshot.TypeOf(Environment.ProcessId, probeMutex);
            ushort sectionIndex = _snapshot.TypeOf(Environment.ProcessId, probeSection);

            if (eventIndex == 0 || mutexIndex == 0 || sectionIndex == 0)
            {
                Note?.Invoke("Instance object types unknown.");
                return null;
            }

            return new Types(mutexIndex, eventIndex, sectionIndex);
        }
        finally
        {
            CloseHandle(probeEvent);
            CloseHandle(probeMutex);
            CloseHandle(probeSection);
        }
    }

    private static string? ReadName(IntPtr handle)
    {
        int size = 8192;
        IntPtr buffer = Marshal.AllocHGlobal(size);

        try
        {
            int status = NtQueryObject(handle, ObjectNameInformation, buffer, size, out _);
            if (status != 0)
            {
                return null;
            }

            int length = Marshal.ReadInt16(buffer);
            if (length <= 2)
            {
                return null;
            }

            IntPtr text = Marshal.ReadIntPtr(buffer, IntPtr.Size == 8 ? 8 : 4);
            return text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, length / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
    }

    private readonly record struct Types(ushort Mutex, ushort Event, ushort Section);

    private sealed class Snapshot
    {
        private IntPtr _buffer;
        private int _size;

        public int Count { get; private set; }

        public int Stride => Marshal.SizeOf<HandleEntry>();

        public bool Refresh()
        {
            if (_buffer == IntPtr.Zero)
            {
                _size = 32 * 1024 * 1024;
                _buffer = Marshal.AllocHGlobal(_size);
            }

            int status = NtQuerySystemInformation(
                SystemExtendedHandleInformation, _buffer, _size, out int needed);

            if (status == StatusInfoLengthMismatch)
            {
                Marshal.FreeHGlobal(_buffer);
                _size = Math.Max(needed * 2, 64 * 1024 * 1024);
                _buffer = Marshal.AllocHGlobal(_size);

                status = NtQuerySystemInformation(
                    SystemExtendedHandleInformation, _buffer, _size, out _);
            }

            if (status != 0)
            {
                Count = 0;
                return false;
            }

            Count = (int)Marshal.ReadIntPtr(_buffer);
            return true;
        }

        public HandleEntry Read(int index, int stride) =>
            Marshal.PtrToStructure<HandleEntry>(IntPtr.Add(_buffer, 16 + index * stride));

        public ushort TypeOf(int pid, IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return 0;
            }

            int stride = Stride;

            for (int i = 0; i < Count; i++)
            {
                HandleEntry entry = Read(i, stride);
                if (entry.ProcessId.ToInt64() == pid && entry.Handle == handle)
                {
                    return entry.TypeIndex;
                }
            }

            return 0;
        }
    }
}
