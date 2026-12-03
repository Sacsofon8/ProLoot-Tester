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

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Children = { header, tiles, _progress, _thermal, cards, note },
            },
        };

        _sensorTimer.Tick += async (_, _) => await PollSensorsAsync();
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
