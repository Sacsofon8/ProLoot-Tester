using Avalonia.Media;

namespace ProLootTester.UI;

/// <summary>
/// Палитра программы: нейтральный графит (поверхности и текст), один акцент — жёлтый ProLoot —
/// только для главного действия и ключевой цифры. Цвета состояния — приглушённые, как индикаторы стенда.
/// Кисти — одни и те же объекты на всё время работы: при смене темы меняется только их цвет.
/// Дизайн приведён по unslop (Damir Sokolovsky, @heydamir, CC BY 4.0).
/// </summary>
public static class Palette
{
    private sealed record Ramp(
        string Page, string Sidebar, string Card, string Raised, string Hover, string Inset,
        string Text, string Muted, string Dim, string Accent, string Good, string Warn, string Bad);

    private static readonly Ramp Dark = new("#141415", "#0F0F10", "#19191B", "#232325", "#2A2A2D", "#111112",
        "#EDEDED", "#A1A1A6", "#85858B", "#F1DC39", "#4CC38A", "#E5A336", "#E5484D");

    private static readonly Ramp Light = new("#FAFAFA", "#F4F4F5", "#FFFFFF", "#EFEFF1", "#E8E8EA", "#F4F4F5",
        "#171717", "#525252", "#737373", "#8C7600", "#16A34A", "#C2700B", "#DC2626");

    private static Ramp R => Theme.IsLight ? Light : Dark;

    public static Color AccentColor => Color.Parse(R.Accent);
    /// <summary>Жёлтый ProLoot как заливка (кнопки, нажатые клавиши) — одинаковый в обеих темах.</summary>
    public static readonly Color AccentFillColor = Color.Parse("#F1DC39");
    public static Color GoodColor => Color.Parse(R.Good);
    public static Color WarnColor => Color.Parse(R.Warn);
    public static Color BadColor => Color.Parse(R.Bad);
    public static Color TextColor => Color.Parse(R.Text);

    public static readonly SolidColorBrush Page = new(Color.Parse(Dark.Page));
    public static readonly SolidColorBrush Sidebar = new(Color.Parse(Dark.Sidebar));
    public static readonly SolidColorBrush Card = new(Color.Parse(Dark.Card));
    public static readonly SolidColorBrush Raised = new(Color.Parse(Dark.Raised));
    public static readonly SolidColorBrush Hover = new(Color.Parse(Dark.Hover));
    /// <summary>Утопленная поверхность: поля для кликов и касаний, шкалы.</summary>
    public static readonly SolidColorBrush Inset = new(Color.Parse(Dark.Inset));
    /// <summary>Волосяная линия: основной текст с прозрачностью 8 %.</summary>
    public static readonly SolidColorBrush Line = new(WithAlpha(Dark.Text, 0x14));
    public static readonly SolidColorBrush LineStrong = new(WithAlpha(Dark.Text, 0x24));
    public static readonly SolidColorBrush Text = new(Color.Parse(Dark.Text));
    public static readonly SolidColorBrush Muted = new(Color.Parse(Dark.Muted));
    public static readonly SolidColorBrush Dim = new(Color.Parse(Dark.Dim));
    public static readonly SolidColorBrush Accent = new(Color.Parse(Dark.Accent));
    public static readonly SolidColorBrush AccentFill = new(AccentFillColor);
    public static readonly SolidColorBrush OnAccent = new(Color.Parse("#1A1806"));
    /// <summary>Мягкая подложка «годен»: пройденные клавиши, кнопки, клетки.</summary>
    public static readonly SolidColorBrush GoodSoft = new(WithAlpha(Dark.Good, 0x30));
    /// <summary>Раньше — сиреневые подзаголовки; теперь основной текст (иерархия — размером и весом).</summary>
    public static readonly SolidColorBrush Purple = Text;
    /// <summary>Раньше — фон плашек значков; теперь приподнятая поверхность.</summary>
    public static readonly SolidColorBrush IconBg = Raised;

    /// <summary>Шрифт интерфейса и моноширинный для цифр (встроены, кириллица и казахский алфавит).</summary>
    public static readonly FontFamily Sans = new("avares://ProLootTester/Assets/Fonts#Geist");
    public static readonly FontFamily Mono = new("avares://ProLootTester/Assets/Fonts#Geist Mono");

    /// <summary>Основной текст с заданной прозрачностью — для нейтральных графиков.</summary>
    public static Color TextAlpha(byte alpha) => Color.FromArgb(alpha, TextColor.R, TextColor.G, TextColor.B);

    private static Color WithAlpha(string hex, byte alpha)
    {
        var c = Color.Parse(hex);
        return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    /// <summary>Перекрасить все кисти под текущую тему.</summary>
    internal static void ApplyRamp()
    {
        var r = R;
        Page.Color = Color.Parse(r.Page);
        Sidebar.Color = Color.Parse(r.Sidebar);
        Card.Color = Color.Parse(r.Card);
        Raised.Color = Color.Parse(r.Raised);
        Hover.Color = Color.Parse(r.Hover);
        Inset.Color = Color.Parse(r.Inset);
        Line.Color = WithAlpha(r.Text, 0x14);
        LineStrong.Color = WithAlpha(r.Text, 0x24);
        Text.Color = Color.Parse(r.Text);
        Muted.Color = Color.Parse(r.Muted);
        Dim.Color = Color.Parse(r.Dim);
        Accent.Color = Color.Parse(r.Accent);
        GoodSoft.Color = WithAlpha(r.Good, Theme.IsLight ? (byte)0x26 : (byte)0x30);
    }

    /// <summary>Значки рисуются <see cref="LineIcon"/>; глифы Segoe остаются только как ключи.</summary>
    public static string Glyph(string glyph) => glyph;

    public static IBrush Chip(Color c) => new SolidColorBrush(c, 0.12);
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
