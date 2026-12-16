using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Krypt.Services;

public sealed class SingletonGuard : IDisposable
{
    private const string SingletonEventName = "ROBLOX_singletonEvent";
    private const string SingletonMutexName = "ROBLOX_singletonMutex";

    private const uint FileMapRead = 0x0004;
    private const uint FileMapWrite = 0x0002;

    // The current client creates ROBLOX_singletonEvent and keeps a second
    // launch from opening its own window. It no longer creates
    // ROBLOX_singletonMutex, but older clients still do.
    private static readonly object _watchGate = new();
    private static CancellationTokenSource? _watch;

    private readonly object _gate = new();
    private IntPtr _event;
    private IntPtr _mutex;
    private Timer? _retry;
    private volatile bool _enabled;
    private volatile bool _held;
    private bool _waitingNoted;

    public event Action<string>? Note;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled)
            {
                return;
            }

            _enabled = value;

            if (value)
            {
                Start();
            }
            else
            {
                Stop();
            }
        }
    }

    public bool IsHeld => _enabled && _held;

    public string Status => !_enabled ? "Off" : _held ? "On" : "Waiting";

    /// <summary>
    /// Blocks a Roblox singleton name by creating a mutex with that name. The mutex is
    /// not owned, so no thread affinity is needed. If a running client already owns the
    /// name as an event, the name cannot be taken until that client closes.
    /// </summary>
    private void Start()
    {
        lock (_gate)
        {
            if (_retry != null)
            {
                return;
            }

            _waitingNoted = false;
            _retry = new Timer(_ => TryTake(), null, 0, 500);
        }
    }

    private void Stop()
    {
        Timer? retry;

        lock (_gate)
        {
            retry = _retry;
            _retry = null;

            _held = false;
            Close(ref _event);
            Close(ref _mutex);
        }

        retry?.Dispose();
    }

    private void TryTake()
    {
        lock (_gate)
        {
            if (!_enabled || _held)
            {
                return;
            }

            if (_event == IntPtr.Zero)
            {
                _event = CreateMutexW(IntPtr.Zero, false, SingletonEventName);
            }

            if (_event != IntPtr.Zero && _mutex == IntPtr.Zero)
            {
                _mutex = CreateMutexW(IntPtr.Zero, false, SingletonMutexName);
            }

            if (_event != IntPtr.Zero && _mutex != IntPtr.Zero)
            {
                _held = true;
                return;
            }

            Close(ref _event);
            Close(ref _mutex);

            if (!_waitingNoted)
            {
                _waitingNoted = true;
                Note?.Invoke("Close open Roblox clients to let Krypt unlock multi instance.");
            }
        }
    }

    private static void Close(ref IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            CloseHandle(handle);
            handle = IntPtr.Zero;
        }
    }

    /// <summary>
    /// A new app-mode launch reads the window handle from the per-install shared memory
    /// (exe path with backslashes replaced by underscores, ".shm") and hands off to that
    /// window instead of opening. Clearing the handle before a launch lets the client
    /// start as its own window; it writes its own handle back right after starting.
    /// </summary>
    public static void PrepareLaunch(string exePath)
    {
        try
        {
            WithView(exePath, view =>
            {
                if (Marshal.ReadInt32(view, 0) != 0)
                {
                    Marshal.WriteInt64(view, 0);
                }

                return true;
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    /// <summary>
    /// Keeps clearing the previous client's handle while the new client is starting, in
    /// case the previous one writes it back late. Stops as soon as the new client has
    /// written its own process id to the shared memory.
    /// </summary>
    public static void WatchLaunch(string exePath, Process process)
    {
        int pid = process.Id;
        CancellationToken token;

        lock (_watchGate)
        {
            _watch?.Cancel();
            _watch = new CancellationTokenSource();
            token = _watch.Token;
        }

        _ = Task.Run(async () =>
        {
            long start = Stopwatch.GetTimestamp();

            while (!token.IsCancellationRequested && Stopwatch.GetElapsedTime(start).TotalSeconds < 10)
            {
                try
                {
                    if (process.HasExited)
                    {
                        return;
                    }

                    bool done = false;
                    WithView(exePath, view =>
                    {
                        if (Marshal.ReadInt32(view, 8) == pid)
                        {
                            done = true;
                            return true;
                        }

                        if (Marshal.ReadInt32(view, 0) != 0)
                        {
                            Marshal.WriteInt64(view, 0);
                        }

                        return true;
                    });

                    if (done)
                    {
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }

                await Task.Delay(40, token).ContinueWith(_ => { });
            }
        });
    }

    private static void WithView(string exePath, Func<IntPtr, bool> action)
    {
        string name = exePath.Replace('\\', '_') + ".shm";
        IntPtr map = OpenFileMappingW(FileMapRead | FileMapWrite, false, name);
        if (map == IntPtr.Zero)
        {
            return;
        }

        try
        {
            IntPtr view = MapViewOfFile(map, FileMapRead | FileMapWrite, 0, 0, UIntPtr.Zero);
            if (view == IntPtr.Zero)
            {
                return;
            }

            try
            {
                action(view);
            }
            finally
            {
                UnmapViewOfFile(view);
            }
        }
        finally
        {
            CloseHandle(map);
        }
    }

    public void Dispose()
    {
        Enabled = false;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateMutexW(IntPtr attributes, bool initialOwner, string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenFileMappingW(uint desiredAccess, bool inheritHandle, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr mapping, uint desiredAccess, uint offsetHigh, uint offsetLow, UIntPtr bytesToMap);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UnmapViewOfFile(IntPtr address);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
