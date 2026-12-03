using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ProLootTester.Localization;
using ProLootTester.Services;

namespace ProLootTester.UI;

/// <summary>Небольшие фабрики элементов в стиле ProLoot.</summary>
public static class Ui
{
    public static TextBlock Icon(string glyph, double size = 16, IBrush? brush = null)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontFamily = Palette.IconFont,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (brush != null) tb.Foreground = brush;
        return tb;
    }

    public static TextBlock Text(string key, double size = 14, IBrush? brush = null, FontWeight weight = FontWeight.Normal)
    {
        var tb = new TextBlock { FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        if (brush != null) tb.Foreground = brush;
        Loc.Bind(tb, key);
        return tb;
    }

    public static Border Card(Control child) => new()
    {
        Background = Palette.Card,
        BorderBrush = Palette.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(20, 18),
        Child = child,
    };

    /// <summary>Квадратная плашка с иконкой, как у телефона на сайте.</summary>
    public static Border IconBadge(string glyph, double size = 36) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(9),
        Background = Palette.IconBg,
        BorderBrush = Palette.Line,
        BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            Text = glyph,
            FontFamily = Palette.IconFont,
            FontSize = size * 0.45,
            Foreground = Palette.Accent,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    public static Button MakeButton(string key, string glyph, string cssClass)
    {
        var label = Text(key, 13);
        label.TextWrapping = TextWrapping.NoWrap;
        var b = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { Icon(glyph, 13), label },
            },
        };
        b.Classes.Add(cssClass);
        return b;
    }

    /// <summary>Заголовок раздела: крупное название + подзаголовок.</summary>
    public static StackPanel PageTitle(string titleKey, string? subtitleKey)
    {
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(Text(titleKey, 28, weight: FontWeight.Bold));
        if (subtitleKey != null) sp.Children.Add(Text(subtitleKey, 14, Palette.Muted));
        return sp;
    }

    public static void SetClass(StyledElement el, string cls, bool on)
    {
        if (on && !el.Classes.Contains(cls)) el.Classes.Add(cls);
        if (!on) el.Classes.Remove(cls);
    }

    /// <summary>Кнопки «Всё в порядке» / «Есть проблема» для ручного теста.</summary>
    public static Control ResultBar(string testId)
    {
        var ok = MakeButton("ResultOk", "\uE73E", "result");
        var bad = MakeButton("ResultBad", "\uE711", "result");

        void Sync()
        {
            var r = TestResults.Get(testId);
            SetClass(ok, "good-on", r == TestOutcome.Passed);
            SetClass(bad, "bad-on", r == TestOutcome.Failed);
        }

        ok.Click += (_, _) => TestResults.Set(testId, TestOutcome.Passed);
        bad.Click += (_, _) => TestResults.Set(testId, TestOutcome.Failed);
        TestResults.Changed += Sync;
        Sync();

        var label = Text("Result", 13, Palette.Muted);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.NoWrap;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { label, ok, bad },
        };
    }
}
