using Avalonia;
using ProLootTester.Localization;

namespace ProLootTester;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Loc.Init();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
