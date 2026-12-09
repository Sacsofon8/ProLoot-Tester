using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Раздел «Отчёт»: всё о системе и результатах тестов в одном файле.</summary>
public sealed class ReportPage : UserControl
{
    private readonly Button _save;
    private readonly Button _open;
    private readonly Button _folder;
    private readonly TextBlock _status = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _contents = new();
    private readonly UniformGrid _strip = new() { Rows = 1, Height = 8, Margin = new Thickness(-2, 0) };
    private readonly TextBlock _stripCount = new() { FontSize = 32, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono };
    private readonly TextBlock _stripLegend = new() { FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };

    /// <summary>Все проверки для тест-полоски: ручные (как в меню) и прогоны нагрузки.</summary>
    private static readonly (string Id, string Key)[] StripChecks =
    [
        ("display.colors", "TestColors"), ("display.gradients", "TestGradients"), ("display.motion", "TestMotion"),
        ("keyboard", "NavKeyboard"), ("mouse", "NavMouse"), ("touchpad", "TouchpadTitle"), ("touchscreen", "TouchCoverage"),
        ("pen", "PenTest"), ("gamepad", "NavGamepad"), ("audio.speakers", "SpeakersTitle"), ("audio.mic", "MicTitle"),
        ("cameras", "NavCameras"), ("perf", "NavPerformance"), ("stress", "NavStress"),
    ];
    private string? _savedPath;
    private bool _busy;

    public ReportPage()
    {
        _status.Foreground = Palette.Muted;
        _save = Ui.MakeButton("RepSave", "", "accent");
        _save.Click += async (_, _) => await SaveAsync();
        _open = Ui.MakeButton("RepOpen", "", "ghost");
        _open.Click += (_, _) => { if (_savedPath != null) SensorService.OpenUrl(_savedPath); };
        _folder = Ui.MakeButton("RepFolder", "", "ghost");
        _folder.Click += (_, _) =>
        {
            if (_savedPath == null) return;
            try
            {
                if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_savedPath}\"") { UseShellExecute = true });
                else if (OperatingSystem.IsMacOS()) Process.Start("open", $"-R \"{_savedPath}\"");
                else SensorService.OpenUrl(Path.GetDirectoryName(_savedPath) ?? _savedPath);
            }
            catch { /* ignore */ }
        };
        _open.IsVisible = _folder.IsVisible = false;

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 20),
            Children = { Ui.IconBadge(Glyphs.Report, 44), Ui.PageTitle("NavReport", "RepSubtitle") },
        };

        // Тест-полоска: каждый сегмент — проверка; зелёный — годен, красный — брак, серый — не проверено
        var stripHead = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { _stripCount, Ui.Text("RepStripChecked", 14, Palette.Muted).Also(t => t.VerticalAlignment = VerticalAlignment.Center) },
        };
        var stripCard = Ui.Card(new StackPanel { Spacing = 12, Children = { stripHead, _strip, _stripLegend } });
        stripCard.Margin = new Thickness(0, 0, 0, 12);

        var actions = new WrapPanel { Children = { Spaced(_save), Spaced(_open), Spaced(_folder) } };
        var saveCard = Ui.Card(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("RepFileTitle", ""),
                Ui.Text("RepFileDesc", 13, Palette.Muted),
                actions,
                _status,
            },
        });

        var contentsCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { Widgets.CardTitle("RepContents", ""), _contents, Ui.Text("RepContentsHint", 12, Palette.Dim) },
        });
        contentsCard.Margin = new Thickness(0, 12, 0, 0);

        var note = Ui.Text("RepPrivacy", 12, Palette.Dim);
        note.Margin = new Thickness(2, 12, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, stripCard, saveCard, contentsCard, note },
            },
        };

        AttachedToVisualTree += (_, _) => RenderContents();
        TestResults.Changed += () => Dispatcher.UIThread.Post(RenderContents);
        Loc.Changed += RenderContents;
    }

    private static Control Spaced(Control c)
    {
        c.Margin = new Thickness(0, 0, 12, 8);
        return c;
    }

    private void RenderContents()
    {
        string Done(bool ok) => Loc.T(ok ? "RepIncluded" : "RepNotRun");
        Color? Col(bool ok) => ok ? Palette.GoodColor : null;
        var checks = TestResults.All.Count(kv => kv.Value != TestOutcome.NotRun);
        var rows = new List<(string, string, Color?)>
        {
            (Loc.T("NavSystem"), Loc.T("RepIncluded"), Palette.GoodColor),
            (Loc.T("NavStorage"), Loc.T("RepIncluded"), Palette.GoodColor),
            (Loc.T("NavSensors"), Loc.T(SensorService.Instance.IsOpen ? "RepIncluded" : "RepSensorsLater"), SensorService.Instance.IsOpen ? Palette.GoodColor : null),
            (Loc.T("NavPerformance"), Done(PerfResults.CpuMulti != null), Col(PerfResults.CpuMulti != null)),
            (Loc.T("NavStress"), StressResults.Last is { } s ? $"{s.ModeTitle} · {s.Verdict}" : Loc.T("RepNotRun"), StressResults.Last != null ? Palette.GoodColor : null),
            (Loc.T("NavBattery"), BatteryService.Load() is { } ? Loc.T("RepIncluded") : Loc.T("RepBatteryState"), null),
            (Loc.T("RepChecks"), checks > 0 ? string.Format(Loc.T("RepChecksFmt"), checks) : Loc.T("RepNotRun"), Col(checks > 0)),
        };
        if (StressResults.InterruptedText != null) rows.Add((Loc.T("RepInterrupted"), Loc.T("RepIncluded"), Palette.BadColor));
        Widgets.Rows(_contents, rows);
        RenderStrip();
    }

    private void RenderStrip()
    {
        _strip.Children.Clear();
        int good = 0, bad = 0;
        foreach (var (id, key) in StripChecks)
        {
            var outcome = id switch
            {
                "perf" => PerfResults.CpuMulti != null ? TestOutcome.Passed : TestOutcome.NotRun,
                "stress" => StressResults.Last != null ? TestOutcome.Passed : TestOutcome.NotRun,
                _ => TestResults.Get(id),
            };
            if (outcome == TestOutcome.Passed) good++;
            if (outcome == TestOutcome.Failed) bad++;
            var seg = new Border
            {
                Margin = new Thickness(2, 0),
                CornerRadius = new CornerRadius(2),
                Background = outcome switch
                {
                    TestOutcome.Passed => new SolidColorBrush(Palette.GoodColor),
                    TestOutcome.Failed => new SolidColorBrush(Palette.BadColor),
                    _ => Palette.Raised,
                },
            };
            ToolTip.SetTip(seg, $"{Loc.T(key)} — {Loc.T(outcome switch { TestOutcome.Passed => "RepStripGood", TestOutcome.Failed => "RepStripBad", _ => "RepStripNone" })}");
            _strip.Children.Add(seg);
        }
        _strip.Columns = StripChecks.Length;
        int total = StripChecks.Length;
        _stripCount.Text = $"{good + bad} / {total}";
        _stripLegend.Text = string.Format(Loc.T("RepStripLegendFmt"), good, bad, total - good - bad);
    }

    private async Task SaveAsync()
    {
        if (_busy) return;
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        _busy = true;
        _save.IsEnabled = false;
        try
        {
            _status.Text = Loc.T("RepBuilding") + "…";
            await SensorService.Instance.OpenAsync();
            var lang = Loc.Lang;
            var html = await Task.Run(() => ReportBuilder.Build(lang));

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("RepSave"),
                SuggestedFileName = ReportBuilder.DefaultFileName(),
                DefaultExtension = "html",
                ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType(Loc.T("RepFileType")) { Patterns = ["*.html"] }],
            });
            if (file == null)
            {
                _status.Text = Loc.T("RepCancelled");
                return;
            }
            await using (var stream = await file.OpenWriteAsync())
            {
                if (stream.CanSeek) stream.SetLength(0);
                var bytes = new System.Text.UTF8Encoding(false).GetBytes(html);
                await stream.WriteAsync(bytes);
            }
            _savedPath = file.TryGetLocalPath();
            _status.Text = string.Format(Loc.T("RepSavedFmt"), _savedPath ?? file.Name);
            _open.IsVisible = _folder.IsVisible = _savedPath != null;
        }
        catch (Exception ex)
        {
            _status.Text = $"{Loc.T("RepError")}: {ex.Message}";
        }
        finally
        {
            _busy = false;
            _save.IsEnabled = true;
            RenderContents();
        }
    }
}
