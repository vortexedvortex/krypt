using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Krypt.Services;

public sealed class AfkGuard : IDisposable
{
    private const int IntervalMs = 120_000;
    private const ushort VkF13 = 0x7C;
    private const uint KeyUp = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public Keyboard Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Keyboard
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr Extra;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    private readonly object _gate = new();

    private Timer? _timer;
    private int _nudges;

    public bool Enabled { get; private set; }

    public int Nudges => Volatile.Read(ref _nudges);

    public void Start()
    {
        lock (_gate)
        {
            if (Enabled)
            {
                return;
            }

            Enabled = true;

            _timer = new Timer(_ => Tick(), null, 15_000, IntervalMs);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            Enabled = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Tick()
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            InjectSystemKey();
            Interlocked.Increment(ref _nudges);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private static void InjectSystemKey()
    {
        var inputs = new[]
        {
            new Input
            {
                Type = 1,
                Data = new InputUnion
                {
                    Keyboard = new Keyboard { VirtualKey = VkF13, Scan = 0, Flags = 0 },
                },
            },
            new Input
            {
                Type = 1,
                Data = new InputUnion
                {
                    Keyboard = new Keyboard { VirtualKey = VkF13, Scan = 0, Flags = KeyUp },
                },
            },
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    public void Dispose() => Stop();
}
