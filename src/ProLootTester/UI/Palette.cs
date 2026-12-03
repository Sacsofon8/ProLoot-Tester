using Avalonia.Media;

namespace ProLootTester.UI;

/// <summary>Цвета pro-loot.store для элементов, создаваемых из кода.</summary>
public static class Palette
{
    public static readonly Color AccentColor = Color.Parse("#F1DC39");
    public static readonly Color GoodColor = Color.Parse("#4ADE80");
    public static readonly Color WarnColor = Color.Parse("#F5A524");
    public static readonly Color BadColor = Color.Parse("#F2555A");

    public static readonly IBrush Card = new SolidColorBrush(Color.Parse("#1A1622"));
    public static readonly IBrush Line = new SolidColorBrush(Color.Parse("#2E2838"));
    public static readonly IBrush Text = new SolidColorBrush(Color.Parse("#F5F4F7"));
    public static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#B7AFC3"));
    public static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#777080"));
    public static readonly IBrush Accent = new SolidColorBrush(AccentColor);
    public static readonly IBrush Purple = new SolidColorBrush(Color.Parse("#C3A6DB"));
    public static readonly IBrush IconBg = new SolidColorBrush(Color.Parse("#25172E"));

    /// <summary>Иконки Windows: Segoe Fluent Icons (Win 11) или Segoe MDL2 Assets (Win 10).</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static IBrush Chip(Color c) => new SolidColorBrush(c, 0.16);
}

/// <summary>Глифы меню (одинаковые коды в Segoe Fluent Icons и Segoe MDL2 Assets).</summary>
public static class Glyphs
{
    public const string System = "";
    public const string Sensors = "";
    public const string Storage = "";
    public const string Display = "";
    public const string Keyboard = "";
    public const string Audio = "";
    public const string Camera = "";
    public const string Stress = "";
    public const string Report = "";
    public const string Os = "";
    public const string Cpu = "";
    public const string Ram = "";
    public const string Gpu = "";
    public const string Battery = "";
    public const string Computer = "";
    public const string Refresh = "";
    public const string Copy = "";
}
