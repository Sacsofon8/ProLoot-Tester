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

    /// <summary>Иконки Windows: Segoe Fluent Icons (Win 11) или Segoe MDL2 Assets (Win 10).
    /// В Linux и macOS этих шрифтов нет — там значки заменяются символами Юникода (см. <see cref="Glyph"/>).</summary>
    public static readonly FontFamily IconFont = OperatingSystem.IsWindows()
        ? new("Segoe Fluent Icons, Segoe MDL2 Assets")
        : FontFamily.Default;

    private static readonly Dictionary<char, string> Fallback = new()
    {
        ['\uE706'] = "☀", ['\uE711'] = "✕", ['\uE71A'] = "■", ['\uE71C'] = "▽", ['\uE720'] = "🎤", ['\uE722'] = "📷",
        ['\uE724'] = "➤", ['\uE72C'] = "⟳", ['\uE734'] = "★", ['\uE73E'] = "✓", ['\uE74D'] = "🗑", ['\uE74E'] = "💾",
        ['\uE765'] = "⌨", ['\uE767'] = "🔊", ['\uE768'] = "▶", ['\uE76B'] = "‹", ['\uE76C'] = "›", ['\uE770'] = "🖥",
        ['\uE774'] = "🌐", ['\uE790'] = "🎨", ['\uE7BA'] = "⚠", ['\uE7C8'] = "●", ['\uE7EF'] = "⚙", ['\uE7F4'] = "🖥",
        ['\uE7F6'] = "🎧", ['\uE7F8'] = "💻", ['\uE838'] = "📂", ['\uE83F'] = "🔋", ['\uE896'] = "⬇", ['\uE8A5'] = "📄",
        ['\uE8A7'] = "↗", ['\uE8BD'] = "💬", ['\uE8C8'] = "⧉", ['\uE916'] = "⏱", ['\uE945'] = "⚡", ['\uE950'] = "▦",
        ['\uE9D9'] = "📈", ['\uE9F5'] = "⚙", ['\uE9F9'] = "📋", ['\uEC4A'] = "🚀", ['\uEDA2'] = "💽", ['\uEEA1'] = "▤",
        ['\uE962'] = "🖱", ['\uE7F4'] = "🖥", ['\uE7C9'] = "☝", ['\uEDC6'] = "✎", ['\uE7FC'] = "🎮", ['\uE70F'] = "✎", ['\uE7C0'] = "📏", ['\uEFA5'] = "▭",
    };

    /// <summary>Значок для текущей ОС: в Windows — как есть, в Linux и macOS — символ Юникода.</summary>
    public static string Glyph(string glyph)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrEmpty(glyph)) return glyph;
        return string.Concat(glyph.Select(ch => ch is >= '\uE000' and <= '\uF8FF' ? Fallback.GetValueOrDefault(ch, "•") : ch.ToString()));
    }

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
    public const string Mouse = "";
    public const string Touch = "";
    public const string Pen = "";
    public const string Gamepad = "";
}
