using System.Reflection;
using System.Runtime.InteropServices;

namespace ProLootTester.Services.Input;

/// <summary>
/// Минимальные привязки к SDL2 (геймпады): одна библиотека для Windows, macOS и Linux,
/// знает Xbox, PlayStation, Switch Pro и сотни других контроллеров, умеет вибрацию, гироскоп и тачпад.
/// Сама библиотека SDL2 приходит из пакета Ultz.Native.SDL.
/// </summary>
internal static unsafe class Sdl
{
    private const string Lib = "SDL2";

    static Sdl()
    {
        try { NativeLibrary.SetDllImportResolver(typeof(Sdl).Assembly, Resolve); }
        catch (InvalidOperationException) { /* резолвер уже задан */ }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        string[] candidates = OperatingSystem.IsWindows() ? ["SDL2.dll"]
            : OperatingSystem.IsMacOS() ? ["libSDL2-2.0.dylib", "libSDL2-2.0.0.dylib", "libSDL2.dylib"]
            : ["libSDL2-2.0.so", "libSDL2-2.0.so.0", "libSDL2.so"];
        foreach (var c in candidates)
        {
            var local = Path.Combine(AppContext.BaseDirectory, c);
            if (File.Exists(local) && NativeLibrary.TryLoad(local, out var h)) return h;
        }
        foreach (var c in candidates)
            if (NativeLibrary.TryLoad(c, assembly, path, out var h)) return h;
        return IntPtr.Zero;
    }

    public const uint InitJoystick = 0x200, InitHaptic = 0x1000, InitGameController = 0x2000, InitEvents = 0x4000, InitSensor = 0x8000;

    [DllImport(Lib)] public static extern int SDL_Init(uint flags);
    [DllImport(Lib)] public static extern void SDL_Quit();
    [DllImport(Lib)] public static extern int SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Lib)] public static extern IntPtr SDL_GetError();
    [DllImport(Lib)] public static extern void SDL_PumpEvents();
    [DllImport(Lib)] public static extern void SDL_FlushEvents(uint min, uint max);
    [DllImport(Lib)] public static extern void SDL_GameControllerUpdate();
    [DllImport(Lib)] public static extern int SDL_NumJoysticks();
    [DllImport(Lib)] public static extern int SDL_IsGameController(int index);
    [DllImport(Lib)] public static extern int SDL_JoystickGetDeviceInstanceID(int index);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerOpen(int index);
    [DllImport(Lib)] public static extern void SDL_GameControllerClose(IntPtr c);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetAttached(IntPtr c);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerGetJoystick(IntPtr c);
    [DllImport(Lib)] public static extern int SDL_JoystickInstanceID(IntPtr j);
    [DllImport(Lib)] public static extern int SDL_JoystickCurrentPowerLevel(IntPtr j);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerName(IntPtr c);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetType(IntPtr c);
    [DllImport(Lib)] public static extern int SDL_GameControllerHasButton(IntPtr c, int button);
    [DllImport(Lib)] public static extern byte SDL_GameControllerGetButton(IntPtr c, int button);
    [DllImport(Lib)] public static extern int SDL_GameControllerHasAxis(IntPtr c, int axis);
    [DllImport(Lib)] public static extern short SDL_GameControllerGetAxis(IntPtr c, int axis);
    [DllImport(Lib)] public static extern int SDL_GameControllerRumble(IntPtr c, ushort low, ushort high, uint ms);
    [DllImport(Lib)] public static extern int SDL_GameControllerRumbleTriggers(IntPtr c, ushort left, ushort right, uint ms);
    [DllImport(Lib)] public static extern int SDL_GameControllerHasSensor(IntPtr c, int type);
    [DllImport(Lib)] public static extern int SDL_GameControllerSetSensorEnabled(IntPtr c, int type, int enabled);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetSensorData(IntPtr c, int type, float* data, int count);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetNumTouchpads(IntPtr c);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetNumTouchpadFingers(IntPtr c, int touchpad);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetTouchpadFinger(IntPtr c, int touchpad, int finger, byte* state, float* x, float* y, float* pressure);
    [DllImport(Lib)] public static extern int SDL_GameControllerHasLED(IntPtr c);
    [DllImport(Lib)] public static extern int SDL_GameControllerSetLED(IntPtr c, byte r, byte g, byte b);

    // ---------- Окно (игровой тест) ----------
    public const uint InitVideo = 0x20;
    public const uint WindowShown = 0x4, WindowBorderless = 0x10, WindowFullscreenDesktop = 0x1001, WindowAllowHighDpi = 0x2000, WindowMetal = 0x20000000;
    public const int WindowPosCentered = 0x2FFF0000;

    [DllImport(Lib)] public static extern int SDL_InitSubSystem(uint flags);
    [DllImport(Lib)] public static extern IntPtr SDL_CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string title, int x, int y, int w, int h, uint flags);
    [DllImport(Lib)] public static extern void SDL_DestroyWindow(IntPtr window);
    [DllImport(Lib)] public static extern void SDL_GetVersion(byte* version);
    [DllImport(Lib)] public static extern int SDL_GetWindowWMInfo(IntPtr window, byte* info);
    [DllImport(Lib)] public static extern int SDL_PollEvent(byte* ev);
    [DllImport(Lib)] public static extern int SDL_ShowCursor(int toggle);
    [DllImport(Lib)] public static extern void SDL_GetWindowSize(IntPtr window, int* w, int* h);
    [DllImport(Lib)] public static extern void SDL_GetWindowSizeInPixels(IntPtr window, int* w, int* h);
    [DllImport(Lib)] public static extern IntPtr SDL_Metal_CreateView(IntPtr window);
    [DllImport(Lib)] public static extern IntPtr SDL_Metal_GetLayer(IntPtr view);
    [DllImport(Lib)] public static extern void SDL_Metal_GetDrawableSize(IntPtr window, int* w, int* h);
    [DllImport(Lib)] public static extern void SDL_SetWindowTitle(IntPtr window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);

    /// <summary>Подключить SDL (вызывает статический конструктор с поиском библиотеки).</summary>
    public static void Load() { }

    public static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "";

    private static bool? _ready;
    public static string? InitError { get; private set; }

    /// <summary>Инициализировать один раз: false — библиотеки нет или SDL не запустился.</summary>
    public static bool EnsureInit()
    {
        if (_ready is bool r) return r;
        try
        {
            // Без окна SDL: ввод нужен, даже когда в фокусе окно программы, а не SDL
            SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS4_RUMBLE", "1");
            SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS5_RUMBLE", "1");
            if (SDL_Init(InitJoystick | InitGameController | InitEvents | InitSensor | InitHaptic) != 0
                && SDL_Init(InitJoystick | InitGameController | InitEvents) != 0)
            {
                InitError = Error();
                return (_ready = false).Value;
            }
            return (_ready = true).Value;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            InitError = ex.Message;
            return (_ready = false).Value;
        }
    }
}
