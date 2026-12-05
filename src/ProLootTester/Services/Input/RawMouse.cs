using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProLootTester.Services.Input;

/// <summary>
/// Сырые отчёты мыши Windows (Raw Input): каждый пакет от мыши с точным временем, смещением в
/// «точках» сенсора (до ускорения курсора) и состоянием кнопок. Нужен для частоты опроса, DPI и срывов —
/// обычные сообщения курсора Windows склеивает. Слушает в отдельном потоке через невидимое окно сообщений.
/// </summary>
public static unsafe class RawMouse
{
    public readonly record struct Report(long Ticks, int Dx, int Dy, ushort ButtonFlags, short Wheel);

    /// <summary>Вызывается из потока Raw Input для каждого отчёта.</summary>
    public static event Action<Report>? Received;

    public static bool Supported => OperatingSystem.IsWindows();
    public static bool Running { get; private set; }

    private static Thread? _thread;
    private static IntPtr _hwnd;
    private static WndProc? _proc; // держим делегат, пока окно живо

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(ref WndClassEx wc);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);
    [DllImport("user32")] private static extern uint GetRawInputData(IntPtr hRawInput, uint command, void* data, uint* size, uint headerSize);
    [DllImport("user32")] private static extern int GetMessageW(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32")] private static extern bool TranslateMessage(ref Msg msg);
    [DllImport("user32")] private static extern IntPtr DispatchMessageW(ref Msg msg);
    [DllImport("user32")] private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32")] private static extern void PostQuitMessage(int code);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);

    private const uint WmInput = 0x00FF, WmClose = 0x0010, WmDestroy = 0x0002;

    /// <summary>Запустить приём (повторный вызов ничего не делает).</summary>
    public static void Start()
    {
        if (!Supported || Running) return;
        Running = true;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "RawMouse" };
        _thread.Start();
        ready.Wait(2000);
    }

    public static void Stop()
    {
        if (!Running) return;
        Running = false;
        if (_hwnd != IntPtr.Zero) PostMessageW(_hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    private static void Loop(ManualResetEventSlim ready)
    {
        try
        {
            _proc = Proc;
            var wc = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = GetModuleHandleW(null),
                lpszClassName = "ProLootRawMouse",
            };
            RegisterClassExW(ref wc); // при повторном запуске класс уже есть — это не ошибка
            _hwnd = CreateWindowExW(0, "ProLootRawMouse", "", 0, 0, 0, 0, 0, new IntPtr(-3) /* HWND_MESSAGE */, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) { Running = false; return; }

            // RIDEV_INPUTSINK: отчёты приходят, даже когда окно сообщений не в фокусе
            var dev = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = 0x100, Target = _hwnd };
            if (!RegisterRawInputDevices(&dev, 1, (uint)sizeof(RawInputDevice))) { Running = false; return; }
        }
        finally { ready.Set(); }

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        // Отписка: RIDEV_REMOVE
        var remove = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = 0x1, Target = IntPtr.Zero };
        RegisterRawInputDevices(&remove, 1, (uint)sizeof(RawInputDevice));
        _hwnd = IntPtr.Zero;
        Running = false;
    }

    private static IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmInput)
        {
            var now = Stopwatch.GetTimestamp();
            var buf = stackalloc byte[64];
            uint size = 64;
            var header = (uint)(8 + 2 * IntPtr.Size);
            if (GetRawInputData(lParam, 0x10000003 /* RID_INPUT */, buf, &size, header) != uint.MaxValue
                && *(uint*)buf == 0 /* RIM_TYPEMOUSE */)
            {
                var m = buf + header;
                // RAWMOUSE: usFlags(2) +2, usButtonFlags(2), usButtonData(2), ulRawButtons(4), lLastX(4), lLastY(4)
                var flags = *(ushort*)m;
                var buttonFlags = *(ushort*)(m + 4);
                var buttonData = *(short*)(m + 6);
                var dx = *(int*)(m + 12);
                var dy = *(int*)(m + 16);
                // Абсолютные координаты (планшеты, удалённый стол) — не сенсор мыши
                if ((flags & 1) == 0)
                {
                    try { Received?.Invoke(new Report(now, dx, dy, buttonFlags, (buttonFlags & 0xC00) != 0 ? buttonData : (short)0)); }
                    catch { /* обработчик не должен ронять поток */ }
                }
            }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        if (msg == WmClose) { DestroyWindow(hwnd); return IntPtr.Zero; }
        if (msg == WmDestroy) { PostQuitMessage(0); return IntPtr.Zero; }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }
}
