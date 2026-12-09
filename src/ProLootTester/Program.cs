using Avalonia;
using Avalonia.Threading;
using ProLootTester.Localization;

namespace ProLootTester;

internal static class Program
{
    /// <summary>Журнал сбоев: %AppData%\ProLootTester (Windows), ~/.config/ProLootTester (Linux), ~/Library/Application Support/ProLootTester (macOS).</summary>
    public static string CrashLog => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProLootTester", "crash.log");

    public static void Log(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!);
            File.AppendAllText(CrashLog, $"[{DateTime.Now:O}] {where} · {Environment.OSVersion} · {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}\n{ex}\n\n");
            Console.Error.WriteLine($"{where}: {ex}");
        }
        catch { /* ignore */ }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) Log("unhandled", ex); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log("task", e.Exception); e.SetObserved(); };
        try
        {
            // Игровой тест — отдельный процесс той же программы, без интерфейса Avalonia
            if (args.Length > 0 && args[0] == "--bench3d")
            {
                Environment.ExitCode = Bench3D.BenchHost.Run(args[1..]);
                return;
            }
            Loc.Init();
            UI.Theme.Init();
            if (args.Length > 1 && args[0] == "--screens")
            {
                Environment.ExitCode = Screens.Run(args[1], args.Length > 2 ? args[2] : "ru", args.Length > 3 ? args[3] : "dark");
                return;
            }
            if (Environment.GetEnvironmentVariable("PROLOOT_SERVICETEST") == "1")
            {
                ServiceTest.Run();
                return;
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log("startup", ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .AfterSetup(_ =>
            {
                // Ошибка в одном разделе не должна закрывать всю программу
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                {
                    Log("ui", e.Exception);
                    e.Handled = true;
                };
            })
            .LogToTrace();
}
