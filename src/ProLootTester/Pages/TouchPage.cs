using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ProLootTester.Localization;
using ProLootTester.Services.Input;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Сенсорный экран и перо»: карта касаний, мультитач, точность, перо и нажим.</summary>
public sealed class TouchPage : UserControl
{
    private readonly TextBlock _summary = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };

    public TouchPage()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(0, 0, 0, 22),
            Children = { Ui.IconBadge(Glyphs.Touch, 44), Ui.PageTitle("NavTouch", "TouchSubtitle") },
        };

        var list = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                TestCard(TouchTestKind.Coverage, Glyphs.Touch, "TouchCoverage", "TouchCoverageDesc", "touchscreen"),
                TestCard(TouchTestKind.Multitouch, Glyphs.Touch, "TouchMulti", "TouchMultiDesc", null),
                TestCard(TouchTestKind.Accuracy, Glyphs.Touch, "TouchAccuracy", "TouchAccuracyDesc", null),
                TestCard(TouchTestKind.Pen, Glyphs.Pen, "PenTest", "PenTestDesc", "pen"),
            },
        };

        var note = Ui.Text(OperatingSystem.IsMacOS() ? "TouchNoteMac" : "TouchNote", 13, Palette.Dim);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(2, 4, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Spacing = 14,
                Children =
                {
                    header,
                    list,
                    Ui.Card(new StackPanel { Spacing = 8, Children = { Widgets.CardTitle("TouchResults", Glyphs.Report), _summary } }),
                    note,
                },
            },
        };

        InputResults.Changed += Update;
        Loc.Changed += Update;
        Update();
    }

    private Control TestCard(TouchTestKind kind, string glyph, string titleKey, string descKey, string? resultId)
    {
        var start = Ui.MakeButton("StartTest", "", "accent");
        start.Click += (_, _) =>
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            var w = new TouchTestWindow(kind);
            if (owner != null) w.Show(owner); else w.Show();
        };
        var desc = Ui.Text(descKey, 13, Palette.Muted);
        desc.TextWrapping = TextWrapping.Wrap;
        var right = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { start } };
        if (resultId != null) right.Children.Add(Ui.ResultBar(resultId));
        DockPanel.SetDock(right, Dock.Right);
        return Ui.Card(new DockPanel
        {
            Children =
            {
                right,
                new StackPanel
                {
                    Spacing = 6,
                    Margin = new Thickness(0, 0, 20, 0),
                    Children = { Widgets.CardTitle(titleKey, glyph), desc },
                },
            },
        });
    }

    private void Update()
    {
        var lines = new List<string>();
        if (InputResults.TouchCoveragePct is double c) lines.Add(string.Format(Loc.T("TouchSumCoverageFmt"), c));
        if (InputResults.TouchMaxPoints > 0) lines.Add(string.Format(Loc.T("TouchSumPointsFmt"), InputResults.TouchMaxPoints));
        if (InputResults.TouchAccuracyPx is double a) lines.Add(string.Format(Loc.T("TouchSumAccuracyFmt"), a));
        if (InputResults.PenSeen)
            lines.Add(string.Format(Loc.T("PenSumFmt"), InputResults.PenMaxPressure * 100,
                Loc.T(InputResults.PenEraser ? "Yes" : "No"), Loc.T(InputResults.PenBarrel ? "Yes" : "No")));
        _summary.Text = lines.Count > 0 ? string.Join("\n", lines) : Loc.T("TouchSumNone");
        _summary.Foreground = lines.Count > 0 ? Palette.Text : Palette.Muted;
    }
}
