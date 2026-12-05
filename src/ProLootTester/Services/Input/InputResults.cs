namespace ProLootTester.Services.Input;

/// <summary>Замеры тестов устройств ввода — для общего отчёта.</summary>
public static class InputResults
{
    // Мышь
    public static readonly Dictionary<string, int> Clicks = [];
    public static int Chatter;
    public static int DoubleClicks;
    public static int WheelUp, WheelDown, WheelLeft, WheelRight, WheelReversals;
    public static double? PollPeakHz, PollTypicalHz;
    public static double? MaxSpeed;          // дюймов в секунду (Windows) или пикселей в секунду
    public static bool MaxSpeedInIps;
    public static int SpinOuts;
    public static double? SpinOutSpeed;
    public static int? JitterEvents;
    public static double? DpiMeasured, DpiClaimed;

    // Тачпад
    public static readonly HashSet<string> TouchpadGestures = [];

    // Сенсорный экран и перо
    public static int TouchMaxPoints;
    public static double? TouchCoveragePct;
    public static double? TouchAccuracyPx;
    public static bool PenSeen;
    public static double PenMaxPressure;
    public static bool PenEraser, PenBarrel;

    // Геймпад
    public static string? GamepadName;
    public static int GamepadButtonsTested, GamepadButtonsTotal;
    public static double? LeftDrift, RightDrift;

    public static bool Any =>
        Clicks.Count > 0 || WheelUp + WheelDown > 0 || PollPeakHz != null || MaxSpeed != null || DpiMeasured != null
        || TouchpadGestures.Count > 0 || TouchMaxPoints > 0 || PenSeen || GamepadName != null || JitterEvents != null;

    public static event Action? Changed;
    public static void Notify() => Changed?.Invoke();
}
