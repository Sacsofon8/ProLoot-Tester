using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using ProLootTester.Localization;

namespace ProLootTester;

/// <summary>
/// Снимки всех разделов без окна на экране (Avalonia Headless + Skia): для проверки дизайна в сборке.
/// Запуск: ProLootTester --screens &lt;папка&gt; [язык].
/// </summary>
internal static class Screens
{
    public static int Run(string dir, string lang, string theme)
    {
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        Loc.Set(lang);
        UI.Theme.Set(theme == "light" ? UI.ThemeMode.Light : UI.ThemeMode.Dark, save: false);
        Directory.CreateDirectory(dir);

        var w = new MainWindow { Width = 1280, Height = 800 };
        w.Show();
        Pump(1500);
        var items = w.NavItems;
        for (int i = 0; i < items.Count; i++)
        {
            items[i].IsChecked = true;
            Pump(i == 0 ? 4000 : 2500);
            using var frame = w.CaptureRenderedFrame();
            var path = Path.Combine(dir, $"{i:00}.png");
            frame?.Save(path);
            Console.WriteLine($"SCREEN {i:00} {path}");
        }
        w.Close();
        return 0;
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(25);
        }
    }
}
