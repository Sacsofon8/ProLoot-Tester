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
    /// <summary>Линейный значок lucide; цвет — от текста вокруг или заданный.</summary>
    public static Control Icon(string glyph, double size = 16, IBrush? brush = null)
    {
        var icon = new LineIcon(glyph, size);
        if (brush != null) icon.Foreground = brush;
        return icon;
    }

    /// <summary>Пустое состояние: тихий значок, что случилось и что сделать.</summary>
    public static Border EmptyState(string glyph, string titleKey, string textKey)
    {
        var icon = Icon(glyph, 32, Palette.Dim);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 0, 8);
        var title = Text(titleKey, 16, Palette.Text, FontWeight.Medium);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.TextAlignment = TextAlignment.Center;
        var text = Text(textKey, 14, Palette.Muted);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.TextAlignment = TextAlignment.Center;
        text.MaxWidth = 440;
        var card = Card(new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { icon, title, text } });
        card.Padding = new Thickness(32, 48);
        return card;
    }

    /// <summary>Клавиша-подсказка: моноширинная подпись в рамке.</summary>
    public static Border Keycap(string key) => new()
    {
        Background = Palette.Raised,
        BorderBrush = Palette.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 1),
        MinWidth = 24,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = key, FontFamily = Palette.Mono, FontSize = 12, Foreground = Palette.Muted, HorizontalAlignment = HorizontalAlignment.Center },
    };

    /// <summary>Строка подсказок «клавиша — действие».</summary>
    public static Control KeyHints(params (string Key, string TextKey)[] hints)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, textKey) in hints)
        {
            var t = Text(textKey, 13, Palette.Dim);
            t.TextWrapping = TextWrapping.NoWrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 0, 24, 8),
                Children = { Keycap(key), t },
            });
        }
        return row;
    }

    /// <summary>Индикатор состояния, как светодиод на стенде: точка и текст.</summary>
    public static Control Status(string text, Color color, double fontSize = 13)
    {
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = text, FontSize = fontSize, Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center },
            },
        };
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
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(20),
        Child = child,
    };

    /// <summary>
    /// Раньше — квадратная плашка с жёлтым значком. Теперь у заголовков карточек — тихий значок
    /// цвета вторичного текста, а у заголовка страницы (size ≥ 40) значка нет: название говорит само.
    /// </summary>
    public static Control IconBadge(string glyph, double size = 36)
    {
        if (size >= 40) return new Border { IsVisible = false };
        return Icon(glyph, 18, Palette.Dim);
    }

    public static Button MakeButton(string key, string glyph, string cssClass)
    {
        var label = Text(key, 14);
        label.TextWrapping = TextWrapping.NoWrap;
        label.VerticalAlignment = VerticalAlignment.Center;
        var b = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { Icon(glyph, 16), label },
            },
        };
        b.Classes.Add(cssClass);
        return b;
    }

    /// <summary>Заголовок раздела: крупное название + подзаголовок.</summary>
    public static StackPanel PageTitle(string titleKey, string? subtitleKey)
    {
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(Text(titleKey, 28, weight: FontWeight.Medium));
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

    public static Control InfoCard(InfoSection section)
    {
        var body = new StackPanel { Spacing = 8 };

        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                IconBadge(section.Glyph, 32),
                Text(section.TitleKey, 16, weight: FontWeight.Medium),
            },
        };
        ((TextBlock)title.Children[1]).VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(title);

        foreach (var row in section.Rows)
        {
            if (row.IsHeader)
            {
                body.Children.Add(new TextBlock
                {
                    Text = row.Value(),
                    FontSize = 14,
                    FontWeight = FontWeight.Medium,
                    Foreground = Palette.Text,
                    Margin = new Thickness(0, 12, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                });
                continue;
            }

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("168,*") };
            var label = new TextBlock
            {
                Text = Loc.T(row.LabelKey!),
                Foreground = Palette.Muted,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 12, 0),
            };
            grid.Children.Add(label);

            Control value;
            if (row.Health == Health.None)
            {
                value = new SelectableTextBlock
                {
                    Text = row.Value(),
                    FontSize = 13,
                    Foreground = Palette.Text,
                    TextWrapping = TextWrapping.Wrap,
                };
            }
            else
            {
                var color = row.Health switch
                {
                    Health.Good => Palette.GoodColor,
                    Health.Warn => Palette.WarnColor,
                    _ => Palette.BadColor,
                };
                value = Status(row.Value(), color);
            }
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
            body.Children.Add(grid);
        }

        return Card(body);
    }
}
