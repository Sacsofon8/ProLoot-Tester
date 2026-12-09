using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace ProLootTester.UI;

public enum ThemeMode { System, Light, Dark }

/// <summary>
/// Светлая и тёмная тема. Кисти палитры и ресурсов приложения — одни и те же объекты,
/// при смене темы меняется только их цвет; страницы с цветами из кода пересоздаются (см. MainWindow).
/// </summary>
public static class Theme
{
    public static ThemeMode Mode { get; private set; } = ThemeMode.System;
    public static bool IsLight { get; private set; }
    public static event Action? Changed;

    private static string SettingsFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProLootTester", "theme.txt");

    public static void Init()
    {
        try
        {
            if (File.Exists(SettingsFile) && Enum.TryParse<ThemeMode>(File.ReadAllText(SettingsFile).Trim(), out var m)) Mode = m;
        }
        catch { /* настройки не критичны */ }
    }

    public static void Set(ThemeMode mode, bool save = true)
    {
        Mode = mode;
        if (save)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                File.WriteAllText(SettingsFile, mode.ToString());
            }
            catch { /* ignore */ }
        }
        Apply();
    }

    /// <summary>Следить за темой системы (режим «Как в системе»).</summary>
    public static void Watch()
    {
        var ps = Application.Current?.PlatformSettings;
        if (ps != null) ps.ColorValuesChanged += (_, _) => { if (Mode == ThemeMode.System) Dispatcher.UIThread.Post(Apply); };
    }

    public static void Apply()
    {
        var app = Application.Current;
        if (app == null) return;
        bool light = Mode == ThemeMode.Light
                     || (Mode == ThemeMode.System && app.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light);
        IsLight = light;
        app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
        Palette.ApplyRamp();

        var text = Palette.TextColor;
        Color A(byte a) => Color.FromArgb(a, text.R, text.G, text.B);
        var good = Palette.GoodColor;
        var bad = Palette.BadColor;
        Set(app, "BgBrush", Palette.Page.Color);
        Set(app, "SidebarBrush", Palette.Sidebar.Color);
        Set(app, "CardBrush", Palette.Card.Color);
        Set(app, "RaisedBrush", Palette.Raised.Color);
        Set(app, "LineBrush", A(0x14));
        Set(app, "LineStrongBrush", A(0x24));
        Set(app, "PillActiveBorderBrush", A(0x40));
        Set(app, "TextBrush", text);
        Set(app, "AccentInkBrush", Palette.Accent.Color);
        Set(app, "MutedBrush", Palette.Muted.Color);
        Set(app, "DimBrush", Palette.Dim.Color);
        Set(app, "NavHoverBrush", Color.Parse(light ? "#EBEBED" : "#19191B"));
        Set(app, "NavActiveBrush", Color.Parse(light ? "#E4E4E7" : "#232325"));
        Set(app, "GhostHoverBrush", Palette.Hover.Color);
        Set(app, "GhostPressedBrush", Color.Parse(light ? "#E2E2E4" : "#1F1F21"));
        Set(app, "GoodBgBrush", Color.FromArgb(0x1A, good.R, good.G, good.B));
        Set(app, "GoodBorderBrush", Color.FromArgb(0x66, good.R, good.G, good.B));
        Set(app, "GoodTextBrush", good);
        Set(app, "BadBgBrush", Color.FromArgb(0x1A, bad.R, bad.G, bad.B));
        Set(app, "BadBorderBrush", Color.FromArgb(0x66, bad.R, bad.G, bad.B));
        Set(app, "BadTextBrush", bad);
        Changed?.Invoke();
    }

    private static void Set(Application app, string key, Color c)
    {
        if (app.Resources.TryGetResource(key, null, out var v) && v is SolidColorBrush b) b.Color = c;
    }

    // ---------- Заголовок окна Windows в цвет программы ----------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Тёмный (или светлый) системный заголовок окна и его цвет — Windows 10 1809+ и 11.</summary>
    public static void ApplyCaption(Window window)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var h = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (h == IntPtr.Zero) return;
            int dark = IsLight ? 0 : 1;
            DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
            var c = Palette.Sidebar.Color;
            int caption = c.R | (c.G << 8) | (c.B << 16);
            DwmSetWindowAttribute(h, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR (Windows 11)
            var t = Palette.TextColor;
            int textColor = t.R | (t.G << 8) | (t.B << 16);
            DwmSetWindowAttribute(h, 36, ref textColor, sizeof(int)); // DWMWA_TEXT_COLOR (Windows 11)
        }
        catch { /* старые версии Windows: обычный заголовок */ }
    }
}
