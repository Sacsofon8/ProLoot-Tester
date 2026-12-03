using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LibreHardwareMonitor.Hardware;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Последние результаты тестов производительности (для отчёта и будущего рейтинга).</summary>
public static class PerfResults
{
    public static List<CpuResult>? Cpu;
    public static double? CpuSingle, CpuMulti;
    public static MemoryResult? Memory;
    public static float? MaxCpuTemp, MaxCpuPower;

    /// <summary>UUID текущего полного прогона и время его окончания.</summary>
    public static string? RunId;
    public static DateTimeOffset FinishedAt;

    /// <summary>JSON, собранный для этого прогона: при повторе отправляется без изменений.</summary>
    public static string? Payload;
}

/// <summary>Раздел «Производительность»: процессор (1 поток и все потоки) и память.</summary>
public sealed class PerformancePage : UserControl
{
    private static readonly TimeSpan CpuDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MemDuration = TimeSpan.FromSeconds(2);

    private readonly Button _start;
    private readonly ProgressBar _progress = new() { Minimum = 0, Height = 6, Margin = new Thickness(0, 14, 0, 0), IsVisible = false };
    private readonly TextBlock _status = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _thermal = new() { FontSize = 13, Margin = new Thickness(0, 10, 0, 0) };

    private readonly TextBlock _tileSingle = Big(), _tileMulti = Big(), _tileRead = Big(), _tileLatency = Big();
    private readonly TextBlock _tileMultiSub = Small();
    private readonly Grid _cpuTable = new() { ColumnDefinitions = new ColumnDefinitions("*,130,130,110") };
    private readonly Grid _memTable = new() { ColumnDefinitions = new ColumnDefinitions("*,130") };
    private readonly DispatcherTimer _sensorTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private CancellationTokenSource? _cts;
    private bool _sensorBusy;
    private float? _maxTemp, _maxPower;

    // Рейтинг ProLoot
    private readonly Button _send;
    private readonly Button _open;
    private readonly Button _delete;
    private readonly TextBlock _rankStatus = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private Submission? _submission;
    private bool _sending;
    private bool _retryPending;
    private bool _confirmDelete;

    public PerformancePage()
    {
        _status.Foreground = Palette.Muted;
        _thermal.Foreground = Palette.Muted;
        _progress.Foreground = Palette.Accent;

        _start = Ui.MakeButton("PerfStart", "", "accent");
        _start.VerticalAlignment = VerticalAlignment.Center;
        _start.Click += async (_, _) => await ToggleAsync();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { _status, _start } };
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { Ui.IconBadge("", 44), Ui.PageTitle("NavPerformance", "PerfSubtitle") },
        });

        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-7, 0, -7, 0) };
        tiles.Children.Add(Tile("TileCpuSingle", _tileSingle, Small("PointsUnit")));
        tiles.Children.Add(Tile("TileCpuMulti", _tileMulti, _tileMultiSub));
        tiles.Children.Add(Tile("TileMemRead", _tileRead, Small("UnitGBsLong")));
        tiles.Children.Add(Tile("TileMemLatency", _tileLatency, Small("UnitNs")));

        var cpuCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { CardTitle("SecCpu", Glyphs.Cpu), _cpuTable },
        });
        var memCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { CardTitle("SecRam", Glyphs.Ram), _memTable },
        });
        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,14,2*"), Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetColumn(memCard, 2);
        cards.Children.Add(cpuCard);
        cards.Children.Add(memCard);

        var note = Ui.Text("PerfNote", 12, Palette.Dim);
        note.Margin = new Thickness(2, 14, 0, 0);

        // ---------- Рейтинг ProLoot ----------
        _send = Ui.MakeButton("RatingSend", "\uE724", "accent");
        _send.Click += async (_, _) => await SendAsync();
        _open = Ui.MakeButton("RatingOpen", "\uE8A7", "ghost");
        _open.Click += (_, _) => { if (_submission?.Url is string url) SensorService.OpenUrl(url); };
        _delete = Ui.MakeButton("RatingDelete", "\uE74D", "ghost");
        _delete.Click += async (_, _) => await DeleteAsync();
        var ratingLink = Ui.MakeButton("RatingPage", "\uE774", "pill");
        ratingLink.Click += (_, _) => SensorService.OpenUrl(RatingService.RatingPage);
        _rankStatus.Foreground = Palette.Muted;

        var rankTitle = Ui.Text("RatingTitle", 16, weight: FontWeight.SemiBold);
        rankTitle.VerticalAlignment = VerticalAlignment.Center;
        var rankHeader = new DockPanel();
        DockPanel.SetDock(ratingLink, Dock.Right);
        rankHeader.Children.Add(ratingLink);
        rankHeader.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge("\uE734", 32), rankTitle },
        });
        var rankCard = Ui.Card(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                rankHeader,
                Ui.Text("RatingDesc", 13, Palette.Muted),
                new WrapPanel { Children = { Spaced(_send), Spaced(_open), Spaced(_delete) } },
                _rankStatus,
            },
        });
        rankCard.Margin = new Thickness(0, 14, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Children = { header, tiles, _progress, _thermal, cards, rankCard, note },
            },
        };

        _sensorTimer.Tick += async (_, _) => await PollSensorsAsync();
        _submission = RatingService.LoadLatest();
        Loc.Changed += RenderRating;
        Loc.Changed += Render;
        Render();
    }

    // ---------- Запуск ----------

    private async Task ToggleAsync()
    {
        if (_cts != null)
        {
            _cts.Cancel();
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        PerfResults.Cpu = null;
        PerfResults.CpuSingle = PerfResults.CpuMulti = null;
        PerfResults.Memory = null;
        _maxTemp = _maxPower = null;
        SetButton(running: true);

        var threads = Environment.ProcessorCount;
        var steps = PerfBenchmark.CpuTests.Length * 2 + 4;
        _progress.Maximum = steps;
        _progress.Value = 0;
        _progress.IsVisible = true;
        Render();

        try
        {
            // Датчики нужны только для информации о нагреве; тест идёт и без них.
            await SensorService.Instance.OpenAsync();
            _sensorTimer.Start();

            var cpu = new List<CpuResult>();
            foreach (var test in PerfBenchmark.CpuTests)
            {
                Stage($"{Loc.T(test.Key)} · {Loc.T("OneThread")}");
                var single = await Task.Run(() => PerfBenchmark.RunCpu(test, 1, CpuDuration, ct), ct) * test.PointsPerUnit;
                _progress.Value++;

                Stage($"{Loc.T(test.Key)} · {string.Format(Loc.T("ThreadsFmt"), threads)}");
                var multi = await Task.Run(() => PerfBenchmark.RunCpu(test, threads, CpuDuration, ct), ct) * test.PointsPerUnit;
                _progress.Value++;

                cpu.Add(new CpuResult(test.Key, single, multi));
                PerfResults.Cpu = cpu.ToList();
                Render();
            }
            PerfResults.CpuSingle = GeoMean(cpu.Select(c => c.SingleScore));
            PerfResults.CpuMulti = GeoMean(cpu.Select(c => c.MultiScore));
            Render();

            var memory = await Task.Run(() => PerfBenchmark.RunMemory(MemDuration, key => Dispatcher.UIThread.Post(() =>
            {
                Stage(Loc.T(key));
                _progress.Value++;
            }), ct), ct);
            PerfResults.Memory = memory;
            _status.Text = Loc.T("PerfDone");

            // Новый полный прогон — новый run_id; JSON соберётся при отправке.
            PerfResults.RunId = RatingService.NewRunId();
            PerfResults.FinishedAt = DateTimeOffset.Now;
            PerfResults.Payload = null;
            _retryPending = false;
        }
        catch (OperationCanceledException)
        {
            _status.Text = Loc.T("PerfCancelled");
        }
        catch (Exception ex)
        {
            _status.Text = $"{Loc.T("PerfError")}: {ex.Message}";
        }
        finally
        {
            _sensorTimer.Stop();
            PerfResults.MaxCpuTemp = _maxTemp;
            PerfResults.MaxCpuPower = _maxPower;
            _cts.Dispose();
            _cts = null;
            _progress.IsVisible = false;
            SetButton(running: false);
            GC.Collect();
            Render();
        }
    }

    private void Stage(string text) => _status.Text = text + "…";

    private void SetButton(bool running)
    {
        if (((StackPanel)_start.Content!).Children[1] is TextBlock label)
            label.Text = Loc.T(running ? "PerfStop" : "PerfStart");
    }

    private static double GeoMean(IEnumerable<double> values)
    {
        var list = values.Where(v => v > 0).ToList();
        return list.Count == 0 ? 0 : Math.Exp(list.Average(Math.Log));
    }

    /// <summary>Пока идёт тест — следим за температурой и мощностью процессора.</summary>
    private async Task PollSensorsAsync()
    {
        if (_sensorBusy || !SensorService.Instance.IsOpen) return;
        _sensorBusy = true;
        try
        {
            var data = await Task.Run(SensorService.Instance.Read);
            var cpu = data.Where(h => h.Type == HardwareType.Cpu).SelectMany(h => h.Sensors).ToList();
            var temp = cpu.Where(s => s.Type == SensorType.Temperature && s.Value != null && !SensorNames.IsThreshold(s.Name))
                          .Select(s => s.Value).Max();
            var power = cpu.Where(s => s.Type == SensorType.Power && s.Value != null &&
                                       (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)))
                           .Select(s => s.Value).Max();
            if (temp is float t) _maxTemp = Math.Max(_maxTemp ?? t, t);
            if (power is float p) _maxPower = Math.Max(_maxPower ?? p, p);
            RenderThermal();
        }
        catch { /* датчики не критичны */ }
        finally { _sensorBusy = false; }
    }

    // ---------- Отображение ----------

    private void Render()
    {
        var c = CultureInfo.CurrentCulture;
        var threads = Environment.ProcessorCount;

        _tileSingle.Text = PerfResults.CpuSingle is double s ? s.ToString("N0", c) : "—";
        _tileMulti.Text = PerfResults.CpuMulti is double m ? m.ToString("N0", c) : "—";
        _tileMultiSub.Text = $"{Loc.T("PointsUnit")} · {string.Format(Loc.T("ThreadsFmt"), threads)}";
        _tileRead.Text = PerfResults.Memory is { } mr ? mr.ReadGBs.ToString("0.0", c) : "—";
        _tileLatency.Text = PerfResults.Memory is { } ml ? ml.LatencyNs.ToString("0.0", c) : "—";

        // Таблица процессора
        _cpuTable.Children.Clear();
        _cpuTable.RowDefinitions.Clear();
        AddRow(_cpuTable, 0, Head(""), Head(Loc.T("OneThread"), true), Head(string.Format(Loc.T("ThreadsFmt"), threads), true), Head(Loc.T("Scaling"), true));
        int row = 1;
        foreach (var test in PerfBenchmark.CpuTests)
        {
            var r = PerfResults.Cpu?.FirstOrDefault(x => x.Key == test.Key);
            AddRow(_cpuTable, row++,
                Cell(Loc.T(test.Key), Palette.Muted),
                Cell(r != null ? r.SingleScore.ToString("N0", c) : "—", Palette.Text, true),
                Cell(r != null ? r.MultiScore.ToString("N0", c) : "—", Palette.Text, true),
                Cell(r != null && r.SingleScore > 0 ? $"×{r.MultiScore / r.SingleScore:0.0}" : "—", Palette.Purple, true));
        }
        AddRow(_cpuTable, row,
            Cell(Loc.T("TotalScore"), Palette.Accent, bold: true),
            Cell(PerfResults.CpuSingle is double ts ? ts.ToString("N0", c) : "—", Palette.Accent, true, true),
            Cell(PerfResults.CpuMulti is double tm ? tm.ToString("N0", c) : "—", Palette.Accent, true, true),
            Cell(PerfResults.CpuSingle is double a && PerfResults.CpuMulti is double b && a > 0 ? $"×{b / a:0.0}" : "—", Palette.Purple, true));

        // Таблица памяти
        _memTable.Children.Clear();
        _memTable.RowDefinitions.Clear();
        var mem = PerfResults.Memory;
        string Gbs(double? v) => v is double d ? $"{d.ToString("0.0", c)} {Loc.T("UnitGBsLong")}" : "—";
        AddRow(_memTable, 0, Cell(Loc.T("MemRead"), Palette.Muted), Cell(Gbs(mem?.ReadGBs), Palette.Text, true));
        AddRow(_memTable, 1, Cell(Loc.T("MemWrite"), Palette.Muted), Cell(Gbs(mem?.WriteGBs), Palette.Text, true));
        AddRow(_memTable, 2, Cell(Loc.T("MemCopy"), Palette.Muted), Cell(Gbs(mem?.CopyGBs), Palette.Text, true));
        AddRow(_memTable, 3, Cell(Loc.T("MemLatency"), Palette.Muted),
            Cell(mem != null ? $"{mem.LatencyNs.ToString("0.0", c)} {Loc.T("UnitNs")}" : "—", Palette.Text, true));

        RenderThermal();
        if (_cts == null) SetButton(running: false);
        RenderRating();
    }

    private void RenderThermal()
    {
        var c = CultureInfo.CurrentCulture;
        var parts = new List<string>();
        var temp = _cts != null ? _maxTemp : PerfResults.MaxCpuTemp;
        var power = _cts != null ? _maxPower : PerfResults.MaxCpuPower;
        if (temp is float t) parts.Add($"{Loc.T("MaxCpuTemp")}: {t.ToString("0", c)} °C");
        if (power is float p) parts.Add($"{Loc.T("MaxCpuPower")}: {p.ToString("0", c)} {Loc.T("UnitW")}");
        _thermal.Text = string.Join("   ·   ", parts);
        _thermal.IsVisible = parts.Count > 0;
    }

    // ---------- Рейтинг ProLoot ----------

    private static Control Spaced(Control c)
    {
        c.Margin = new Thickness(0, 0, 10, 8);
        return c;
    }

    private static void SetLabel(Button b, string text)
    {
        if (((StackPanel)b.Content!).Children[1] is TextBlock label) label.Text = text;
    }

    private bool CanSend =>
        _cts == null && !_sending && PerfResults.RunId != null && RatingService.HasCompleteCpu(PerfResults.Cpu);

    private void RenderRating()
    {
        if (_send == null) return;
        _send.IsEnabled = CanSend;
        SetLabel(_send, Loc.T(_retryPending ? "RatingRetry" : "RatingSend"));

        var hasResult = _submission is { Deleted: false, Url: not null };
        _open.IsVisible = hasResult;
        _delete.IsVisible = _submission is { Deleted: false, Id: not null, DeleteToken: not null };
        SetLabel(_delete, Loc.T(_confirmDelete ? "RatingDeleteConfirm" : "RatingDelete"));

        if (_sending) return; // текст статуса задаёт сама отправка
        if (PerfResults.RunId == null && _submission == null)
            _rankStatus.Text = Loc.T("RatingNeedRun");
        else if (_submission is { Deleted: true })
            _rankStatus.Text = Loc.T("RatingDeleted");
        else if (_submission != null && string.IsNullOrEmpty(_rankStatus.Text))
            _rankStatus.Text = string.Format(Loc.T("RatingLastFmt"), _submission.SubmittedAt.LocalDateTime.ToString("g"));
    }

    private async Task SendAsync()
    {
        if (!CanSend || PerfResults.RunId is not string runId || PerfResults.Cpu is not { } cpu) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        _sending = true;
        _send.IsEnabled = false;
        try
        {
            // Первая отправка этого прогона: собрать JSON и спросить согласие.
            if (PerfResults.Payload == null)
            {
                _rankStatus.Text = Loc.T("RatingPreparing");
                var lang = Loc.Lang;
                var checks = TestResults.All.ToDictionary(k => k.Key, v => v.Value);
                var payload = await Task.Run(() =>
                {
                    var disks = StorageService.Collect();
                    return RatingService.BuildPayload(runId, PerfResults.FinishedAt, cpu, PerfResults.CpuSingle, PerfResults.CpuMulti,
                        Environment.ProcessorCount, PerfResults.MaxCpuTemp, PerfResults.MaxCpuPower, PerfResults.Memory,
                        disks, DiskRunStore.Last, checks, lang);
                });

                if (owner == null || !await ConsentDialog.AskAsync(owner, payload))
                {
                    _rankStatus.Text = Loc.T("RatingConsentDeclined");
                    return;
                }
                PerfResults.Payload = payload;
            }

            _rankStatus.Text = Loc.T("RatingSending");
            var payloadToSend = PerfResults.Payload!;
            var outcome = await RatingService.SubmitAsync(runId, payloadToSend);
            switch (outcome.State)
            {
                case SubmitState.Accepted:
                    _submission = outcome.Submission;
                    _retryPending = false;
                    _rankStatus.Text = Loc.T("RatingAccepted");
                    break;
                case SubmitState.PendingReview:
                    _submission = outcome.Submission;
                    _retryPending = false;
                    _rankStatus.Text = Loc.T("RatingPending");
                    break;
                case SubmitState.RateLimited:
                    _retryPending = true;
                    _rankStatus.Text = $"{Loc.T("RatingRateLimited")} ({outcome.Error})";
                    break;
                case SubmitState.NetworkError:
                    _retryPending = true;
                    _rankStatus.Text = $"{Loc.T("RatingNetwork")} ({outcome.Error})";
                    break;
                default:
                    _rankStatus.Text = $"{Loc.T("RatingRejected")}: {outcome.Error}";
                    break;
            }
        }
        catch (Exception ex)
        {
            _rankStatus.Text = $"{Loc.T("RatingRejected")}: {ex.Message}";
        }
        finally
        {
            _sending = false;
            RenderRating();
        }
    }

    private async Task DeleteAsync()
    {
        if (_submission is not { } submission) return;
        if (!_confirmDelete)
        {
            _confirmDelete = true;
            RenderRating();
            DispatcherTimer.RunOnce(() => { _confirmDelete = false; RenderRating(); }, TimeSpan.FromSeconds(6));
            return;
        }
        _confirmDelete = false;
        _delete.IsEnabled = false;
        var outcome = await RatingService.DeleteAsync(submission);
        _delete.IsEnabled = true;
        _rankStatus.Text = outcome.State switch
        {
            SubmitState.Deleted => Loc.T("RatingDeleted"),
            SubmitState.NetworkError => $"{Loc.T("RatingNetwork")} ({outcome.Error})",
            _ => $"{Loc.T("RatingDeleteFailed")}: {outcome.Error}",
        };
        RenderRating();
    }

    // ---------- Элементы ----------

    private static TextBlock Big() => new() { FontSize = 30, FontWeight = FontWeight.Bold };

    private static TextBlock Small(string? key = null)
    {
        var tb = new TextBlock { FontSize = 12, Foreground = Palette.Dim };
        if (key != null) Loc.Bind(tb, key);
        return tb;
    }

    private static Control Tile(string titleKey, TextBlock value, TextBlock sub)
    {
        var card = Ui.Card(new StackPanel
        {
            Spacing = 4,
            Children = { Ui.Text(titleKey, 13, Palette.Muted), value, sub },
        });
        card.Margin = new Thickness(7, 0, 7, 0);
        card.Padding = new Thickness(18, 14);
        return card;
    }

    private static Control CardTitle(string key, string glyph)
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

    private static TextBlock Head(string text, bool right = false) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Palette.Dim,
        TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
        Margin = new Thickness(0, 0, 0, 4),
    };

    private static TextBlock Cell(string text, IBrush brush, bool right = false, bool bold = false) => new()
    {
        Text = text,
        FontSize = 14,
        Foreground = brush,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
        Margin = new Thickness(0, 3),
    };

    private static void AddRow(Grid grid, int row, params Control[] cells)
    {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetRow(cells[i], row);
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
    }
}
