using System.Diagnostics;

namespace Krypt.Services;

public sealed class SingletonGuard : IDisposable
{
    private const string SingletonEventName = "ROBLOX_singletonEvent";
    private const string SingletonMutexName = "ROBLOX_singletonMutex";

    private readonly object _gate = new();
    private Thread? _thread;
    private ManualResetEventSlim? _stop;
    private volatile bool _enabled;
    private volatile bool _held;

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

    public string Status => !_enabled ? "Off" : _held ? "On" : "Waiting";

    private void Start()
    {
        lock (_gate)
        {
            if (_thread != null)
            {
                return;
            }

            _stop = new ManualResetEventSlim(false);
            ManualResetEventSlim stop = _stop;
            _thread = new Thread(() => Run(stop))
            {
                IsBackground = true,
                Name = "KryptSingletonHolder",
            };
            _thread.Start();
        }
    }

    private void Stop()
    {
        Thread? thread;
        ManualResetEventSlim? stop;

        lock (_gate)
        {
            thread = _thread;
            stop = _stop;
            _thread = null;
            _stop = null;
        }

        stop?.Set();

        if (thread != null && thread != Thread.CurrentThread)
        {
            try
            {
                thread.Join(1500);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }

        _held = false;
    }

    private void Run(ManualResetEventSlim stop)
    {
        EventWaitHandle? ev = null;
        Mutex? mutex = null;
        bool owned = false;

        try
        {
            ev = new EventWaitHandle(false, EventResetMode.ManualReset, SingletonEventName);
            mutex = new Mutex(false, SingletonMutexName);

            bool waitingNoted = false;
            long waitingSince = Environment.TickCount64;

            while (!stop.IsSet)
            {
                bool acquired;
                try
                {
                    acquired = mutex.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                if (acquired)
                {
                    owned = true;
                    _held = true;
                    waitingNoted = false;

                    while (!stop.Wait(250))
                    {
                    }

                    break;
                }

                _held = false;

                if (!waitingNoted && Environment.TickCount64 - waitingSince > 1500)
                {
                    waitingNoted = true;
                    Note?.Invoke("Close open Roblox clients to let Krypt unlock multi instance.");
                }

                stop.Wait(300);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            _held = false;

            if (owned && mutex != null)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }
            }

            try
            {
                ev?.Dispose();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }

            try
            {
                mutex?.Dispose();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }

            stop.Dispose();
        }
    }

    public void Dispose()
    {
        Enabled = false;
    }
}
