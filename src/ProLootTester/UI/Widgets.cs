using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ProLootTester.Localization;

namespace ProLootTester.UI;

/// <summary>Плитки, заголовки карточек и строки «название — значение» для страниц тестов.</summary>
public static class Widgets
{
    public static TextBlock Big() => new() { FontSize = 28, FontWeight = FontWeight.Bold };

    public static TextBlock Small(string? key = null)
    {
        var tb = new TextBlock { FontSize = 12, Foreground = Palette.Dim, TextWrapping = TextWrapping.Wrap };
        if (key != null) Loc.Bind(tb, key);
        return tb;
    }

    /// <summary>Плитка: название, крупное значение, подпись и (необязательно) график.</summary>
    public static Border Tile(string titleKey, TextBlock value, TextBlock sub, Sparkline? spark = null)
    {
        var body = new StackPanel { Spacing = 3, Children = { Ui.Text(titleKey, 13, Palette.Muted), value, sub } };
        if (spark != null)
        {
            spark.Height = 34;
            spark.Margin = new Thickness(0, 6, 0, 0);
            body.Children.Add(spark);
        }
        var card = Ui.Card(body);
        card.Margin = new Thickness(7, 0, 7, 14);
        card.Padding = new Thickness(18, 14);
        return card;
    }

    public static Control CardTitle(string key, string glyph)
    {
        var title = Ui.Text(key, 16, weight: FontWeight.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 6),
            Children = { Ui.IconBadge(glyph, 32), title },
        };
    }

    /// <summary>Таблица «название — значение»: строки задаются заново при каждом обновлении.</summary>
    public static void Rows(Grid grid, IEnumerable<(string Label, string Value, Color? Color)> rows)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        if (grid.ColumnDefinitions.Count == 0) grid.ColumnDefinitions = new ColumnDefinitions("220,*");
        int r = 0;
        foreach (var (label, value, color) in rows)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 12, 3) };
            Control v;
            if (color is Color c)
            {
                v = new Border
                {
                    Background = Palette.Chip(c),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 2),
                    Margin = new Thickness(0, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock { Text = value, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(c), TextWrapping = TextWrapping.Wrap },
                };
            }
            else
            {
                v = new SelectableTextBlock { Text = value, FontSize = 13, Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3) };
            }
            Grid.SetRow(l, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            grid.Children.Add(l);
            grid.Children.Add(v);
            r++;
        }
    }

    public static string Minutes(double min)
    {
        if (min < 1) return $"{min * 60:0} {Loc.T("UnitSec")}";
        var h = (int)(min / 60);
        var m = (int)Math.Round(min - h * 60);
        if (m == 60) { h++; m = 0; }
        return h > 0 ? $"{h} {Loc.T("UnitHour")} {m:00} {Loc.T("UnitMin")}" : $"{m} {Loc.T("UnitMin")}";
    }

    public static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
}
