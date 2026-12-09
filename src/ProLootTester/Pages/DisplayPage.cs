using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using ProLootTester.Localization;
using ProLootTester.Tests;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Экран»: битые пиксели, градиенты, шлейфы.</summary>
public sealed class DisplayPage : UserControl
{
    private readonly StackPanel _screenButtons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly StackPanel _screenRow;
    private int _screenIndex;

    public DisplayPage()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 24),
            Children = { Ui.IconBadge(Glyphs.Display, 44), Ui.PageTitle("NavDisplay", "DisplaySubtitle") },
        };

        var screenLabel = Ui.Text("TargetScreen", 13, Palette.Muted);
        screenLabel.VerticalAlignment = VerticalAlignment.Center;
        _screenRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 16),
            Children = { screenLabel, _screenButtons },
        };

        var list = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                TestCard(ScreenTestKind.Colors, "", "TestColors", "TestColorsDesc", "display.colors"),
                TestCard(ScreenTestKind.Gradients, "", "TestGradients", "TestGradientsDesc", "display.gradients"),
                TestCard(ScreenTestKind.Motion, "", "TestMotion", "TestMotionDesc", "display.motion"),
            },
        };

        var tip = Ui.KeyHints(("→", "ScreenHintNext"), ("←", "ScreenHintPrev"), ("Esc", "ScreenHintExit"));
        tip.Margin = new Thickness(0, 16, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, _screenRow, list, tip },
            },
        };

        AttachedToVisualTree += (_, _) => BuildScreenButtons();
    }

    private IReadOnlyList<Screen> Screens() =>
        TopLevel.GetTopLevel(this)?.Screens?.All ?? [];

    private void BuildScreenButtons()
    {
        var screens = Screens();
        _screenButtons.Children.Clear();
        _screenRow.IsVisible = screens.Count > 1;
        if (_screenIndex >= screens.Count) _screenIndex = 0;

        for (int i = 0; i < screens.Count; i++)
        {
            var index = i;
            var s = screens[i];
            var b = new Button { Content = $"{i + 1}  ·  {s.Bounds.Width}×{s.Bounds.Height}" };
            b.Classes.Add("pill");
            Ui.SetClass(b, "active", i == _screenIndex);
            b.Click += (_, _) =>
            {
                _screenIndex = index;
                foreach (var c in _screenButtons.Children.OfType<Button>())
                    Ui.SetClass(c, "active", ReferenceEquals(c, b));
            };
            _screenButtons.Children.Add(b);
        }
    }

    private Control TestCard(ScreenTestKind kind, string glyph, string titleKey, string descKey, string testId)
    {
        var start = Ui.MakeButton("Start", "", "ghost");
        start.VerticalAlignment = VerticalAlignment.Center;
        start.Click += (_, _) => Launch(kind);

        var desc = Ui.Text(descKey, 13, Palette.Muted);
        desc.MaxWidth = 760;
        desc.HorizontalAlignment = HorizontalAlignment.Left;

        var info = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(16, 0, 16, 0),
            Children =
            {
                Ui.Text(titleKey, 16, weight: FontWeight.Medium),
                desc,
                new Border { Height = 6 },
                Ui.ResultBar(testId),
            },
        };

        var badge = Ui.IconBadge(glyph, 44);
        badge.VerticalAlignment = VerticalAlignment.Top;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(info, 1);
        Grid.SetColumn(start, 2);
        grid.Children.Add(badge);
        grid.Children.Add(info);
        grid.Children.Add(start);
        return Ui.Card(grid);
    }

    private void Launch(ScreenTestKind kind)
    {
        var screens = Screens();
        var target = _screenIndex < screens.Count ? screens[_screenIndex] : null;

        var w = new ScreenTestWindow(kind);
        if (target != null)
        {
            // Ставим окно на выбранный монитор, затем разворачиваем на весь экран.
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Position = target.Bounds.Position;
            w.Width = target.Bounds.Width / target.Scaling;
            w.Height = target.Bounds.Height / target.Scaling;
        }

        var owner = TopLevel.GetTopLevel(this) as Window;
        w.Closed += (_, _) => owner?.Activate();
        w.Show();
        w.WindowState = WindowState.FullScreen;
        w.Activate();
    }
}
