using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Система»: процессор, память, видеокарта, диски, батарея, экраны.</summary>
public sealed class SystemPage : UserControl
{
    private readonly StackPanel _left = new() { Spacing = 14 };
    private readonly StackPanel _right = new() { Spacing = 14 };
    private readonly TextBlock _status = new() { Foreground = Palette.Muted, FontSize = 14 };
    private readonly Button _refresh;
    private readonly Button _copy;
    private List<InfoSection>? _sections;
    private bool _loading;

    public SystemPage()
    {
        _refresh = Ui.MakeButton("Refresh", Glyphs.Refresh, "accent");
        _copy = Ui.MakeButton("CopyReport", Glyphs.Copy, "ghost");
        _refresh.Click += async (_, _) => await LoadAsync();
        _copy.Click += async (_, _) => await CopyAsync();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _copy, _refresh },
        };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { Ui.IconBadge(Glyphs.System, 44), Ui.PageTitle("NavSystem", "SystemSubtitle") },
        });

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14,*") };
        Grid.SetColumn(_right, 2);
        columns.Children.Add(_left);
        columns.Children.Add(_right);

        var root = new DockPanel { Margin = new Thickness(36, 30, 36, 0) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(0, 0, 0, 30),
                Children = { _status, columns },
            },
        });
        Content = root;

        Loc.Bind(_status, "Loading");
        Loc.Changed += Render;
        AttachedToVisualTree += async (_, _) =>
        {
            if (_sections == null && !_loading) await LoadAsync();
        };
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        _refresh.IsEnabled = false;
        _status.IsVisible = true;
        try
        {
            var sections = await Task.Run(SystemInfoService.Collect);
            sections.Add(Displays());
            _sections = sections;
        }
        finally
        {
            _loading = false;
            _refresh.IsEnabled = true;
            _status.IsVisible = false;
        }
        Render();
    }

    /// <summary>Экраны берём из Avalonia (в UI-потоке).</summary>
    private InfoSection Displays()
    {
        var section = new InfoSection("SecDisplays", Glyphs.Display);
        var screens = TopLevel.GetTopLevel(this)?.Screens?.All;
        if (screens == null) return section;
        int n = 1;
        foreach (var s in screens)
        {
            var index = n++;
            var w = s.Bounds.Width;
            var h = s.Bounds.Height;
            var scale = s.Scaling;
            var primary = s.IsPrimary;
            section.Header(() => $"{Loc.T("Display")} {index}");
            section.Add("Resolution", () => $"{w} × {h}");
            section.Add("Scale", () => $"{scale * 100:0} %");
            section.Add("Primary", () => Loc.T(primary ? "Yes" : "No"));
        }
        return section;
    }

    private void Render()
    {
        _left.Children.Clear();
        _right.Children.Clear();
        if (_sections == null) return;

        // Раскладываем карточки по двум колонкам, выравнивая высоту.
        int leftRows = 0, rightRows = 0;
        foreach (var section in _sections)
        {
            if (section.Rows.Count == 0) continue;
            var card = BuildCard(section);
            var weight = section.Rows.Count + 2;
            if (leftRows <= rightRows) { _left.Children.Add(card); leftRows += weight; }
            else { _right.Children.Add(card); rightRows += weight; }
        }
    }

    private static Control BuildCard(InfoSection section)
    {
        var body = new StackPanel { Spacing = 7 };

        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                Ui.IconBadge(section.Glyph, 32),
                Ui.Text(section.TitleKey, 16, weight: FontWeight.SemiBold),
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
                    FontSize = 13,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Palette.Purple,
                    Margin = new Thickness(0, 8, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                });
                continue;
            }

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*") };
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
                value = new Border
                {
                    Background = Palette.Chip(color),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock
                    {
                        Text = row.Value(),
                        FontSize = 12,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(color),
                    },
                };
            }
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
            body.Children.Add(grid);
        }

        return Ui.Card(body);
    }

    private string BuildReportText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ProLoot Tester — {DateTime.Now:g}");
        if (_sections == null) return sb.ToString();
        foreach (var s in _sections)
        {
            if (s.Rows.Count == 0) continue;
            sb.AppendLine();
            sb.AppendLine($"== {Loc.T(s.TitleKey)} ==");
            foreach (var r in s.Rows)
                sb.AppendLine(r.IsHeader ? $"[{r.Value()}]" : $"{Loc.T(r.LabelKey!)}: {r.Value()}");
        }
        return sb.ToString();
    }

    private async Task CopyAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null || _sections == null) return;
        await clipboard.SetTextAsync(BuildReportText());

        // Короткое подтверждение на кнопке
        var label = ((StackPanel)_copy.Content!).Children[1] as TextBlock;
        if (label == null) return;
        label.Text = Loc.T("Copied");
        DispatcherTimer.RunOnce(() => label.Text = Loc.T("CopyReport"), TimeSpan.FromSeconds(1.5));
    }
}
