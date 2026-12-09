using Avalonia.Media;

namespace ProLootTester.UI;

/// <summary>
/// Палитра программы: нейтральный графит (поверхности и текст), один акцент — жёлтый ProLoot —
/// только для главного действия и ключевой цифры. Цвета состояния — приглушённые, как индикаторы стенда.
/// Дизайн приведён по unslop (Damir Sokolovsky, @heydamir, CC BY 4.0).
/// </summary>
public static class Palette
{
    public static readonly Color AccentColor = Color.Parse("#F1DC39");
    public static readonly Color GoodColor = Color.Parse("#4CC38A");
    public static readonly Color WarnColor = Color.Parse("#E5A336");
    public static readonly Color BadColor = Color.Parse("#E5484D");
    public static readonly Color TextColor = Color.Parse("#EDEDED");

    public static readonly IBrush Page = new SolidColorBrush(Color.Parse("#141415"));
    public static readonly IBrush Card = new SolidColorBrush(Color.Parse("#19191B"));
    public static readonly IBrush Raised = new SolidColorBrush(Color.Parse("#232325"));
    /// <summary>Волосяная линия: основной текст с прозрачностью 8 %.</summary>
    public static readonly IBrush Line = new SolidColorBrush(Color.FromArgb(0x14, 0xED, 0xED, 0xED));
    public static readonly IBrush Text = new SolidColorBrush(TextColor);
    public static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#A1A1A6"));
    public static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#85858B"));
    public static readonly IBrush Accent = new SolidColorBrush(AccentColor);
    /// <summary>Раньше — сиреневые подзаголовки; теперь основной текст (иерархия — размером и весом).</summary>
    public static readonly IBrush Purple = Text;
    /// <summary>Раньше — фон плашек значков; теперь приподнятая поверхность.</summary>
    public static readonly IBrush IconBg = Raised;

    /// <summary>Шрифт интерфейса и моноширинный для цифр (встроены, кириллица и казахский алфавит).</summary>
    public static readonly FontFamily Sans = new("avares://ProLootTester/Assets/Fonts#Geist");
    public static readonly FontFamily Mono = new("avares://ProLootTester/Assets/Fonts#Geist Mono");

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
