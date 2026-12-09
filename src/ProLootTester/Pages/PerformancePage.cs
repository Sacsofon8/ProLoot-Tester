using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.Services.Platform;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Последние результаты тестов производительности (для отчёта и будущего рейтинга).</summary>
public static class PerfResults
{
    public static List<CpuResult>? Cpu;
    public static double? CpuSingle, CpuMulti;
    public static MemoryResult? Memory;
    public static float? MaxCpuTemp, MaxCpuPower, MaxCpuClock;
    public static GpuResult? Gpu;
    public static string? GpuError;
    public static VramTestResult? Vram;
    /// <summary>Скорость шины видеокарты, замеренная под нагрузкой.</summary>
    public static BusLink? GpuLink;
    public static BusLink? DiskLink;
    public static float? MaxGpuTemp, MaxGpuPower, MaxGpuClock;
    public static DiskRun? Disk;
    public static string? DiskError;
    public static double? IdleCpuLoad;
    public static string? PowerSource, PowerPlan;
    public static double DurationSeconds;
    public static bool SensorsAvailable;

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
    private readonly ProgressBar _progress = new() { Minimum = 0, Height = 6, Margin = new Thickness(0, 12, 0, 0), IsVisible = false };
    private readonly TextBlock _status = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _thermal = new() { FontSize = 13, Margin = new Thickness(0, 12, 0, 0) };

    private readonly TextBlock _tileSingle = Big(), _tileMulti = Big(), _tileRead = Big(), _tileLatency = Big();
    private readonly TextBlock _tileGpu = Big(), _tileDisk = Big();
    private readonly TextBlock _tileMultiSub = Small(), _tileGpuSub = Small(), _tileDiskSub = Small();
    private readonly Grid _gpuTable = new() { ColumnDefinitions = new ColumnDefinitions("*,150,110") };
    private readonly Grid _diskTable = new() { ColumnDefinitions = new ColumnDefinitions("*,110,110") };
    private readonly TextBlock _gpuAdapter = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _diskModel = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _vramStatus = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _vramButton;
    private readonly CheckBox _withGpu = new() { IsChecked = true };
    private readonly CheckBox _withDisk = new() { IsChecked = true };
    private bool _vramRunning;
    private readonly Grid _cpuTable = new() { ColumnDefinitions = new ColumnDefinitions("*,130,130,110") };
    private readonly Grid _memTable = new() { ColumnDefinitions = new ColumnDefinitions("*,130") };
    private readonly DispatcherTimer _sensorTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private CancellationTokenSource? _cts;
    private bool _sensorBusy;
    private float? _maxTemp, _maxPower, _maxClock, _maxGpuTemp, _maxGpuPower, _maxGpuClock;

    // Рейтинг ProLoot
    private readonly Button _send;
    private readonly Button _open;
    private readonly Button _delete;
    private readonly TextBlock _rankStatus = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private Submission? _submission;
    private bool _sending;
    private bool _retryPending;
    private bool _confirmDelete;
    private readonly StackPanel _compare = new() { Spacing = 8, IsVisible = false };

    public PerformancePage()
    {
        _status.Foreground = Palette.Muted;
        _thermal.Foreground = Palette.Muted;
        _progress.Foreground = Palette.Accent;

        _start = Ui.MakeButton("PerfStart", "", "accent");
        _start.VerticalAlignment = VerticalAlignment.Center;
        _start.Click += async (_, _) => await ToggleAsync();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _status, _start } };
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge("", 44), Ui.PageTitle("NavPerformance", "PerfSubtitle") },
        });

        // Что включить в прогон
        var gpuLabel = Ui.Text("IncludeGpu", 13);
        _withGpu.Content = gpuLabel;
        var diskLabel = new TextBlock { FontSize = 13 };
        _withDisk.Content = diskLabel;
        void DiskLabel() => diskLabel.Text = string.Format(Loc.T("IncludeDiskFmt"), Caps.MountLabel(SystemDrive));
        DiskLabel();
        Loc.Changed += DiskLabel;
        if (!Caps.GpuCompute)
        {
            // Тест видеокарты: Direct3D 11 (Windows) или Metal (macOS); в Linux пока нет
            _withGpu.IsChecked = false;
            _withGpu.IsEnabled = false;
            void Suffix() => gpuLabel.Text = $"{Loc.T("IncludeGpu")} ({Loc.T("NotOnLinuxShort")})";
            Suffix();
            Loc.Changed += Suffix;
        }
        var includeLabel = Ui.Text("IncludeTitle", 13, Palette.Muted);
        includeLabel.VerticalAlignment = VerticalAlignment.Center;
        var options = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 16,
            Margin = new Thickness(2, 0, 0, 12),
            Children = { includeLabel, Ui.Text("IncludeCpuMem", 13, Palette.Dim), _withGpu, _withDisk },
        };
        ((TextBlock)options.Children[1]).VerticalAlignment = VerticalAlignment.Center;

        var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
        tiles.Children.Add(Tile("TileCpuSingle", _tileSingle, Small("PointsUnit")));
        tiles.Children.Add(Tile("TileCpuMulti", _tileMulti, _tileMultiSub));
        tiles.Children.Add(Tile("TileGpu", _tileGpu, _tileGpuSub));
        tiles.Children.Add(Tile("TileMemRead", _tileRead, Small("UnitGBsLong")));
        tiles.Children.Add(Tile("TileMemLatency", _tileLatency, Small("UnitNs")));
        tiles.Children.Add(Tile("TileDiskSeq", _tileDisk, _tileDiskSub));

        // До первого прогона вместо сетки прочерков — что будет измерено и сколько это займёт
        var preList = new StackPanel { Spacing = 8 };
        foreach (var (glyph, key) in new[] { (Glyphs.Cpu, "TileCpuSingle"), (Glyphs.Cpu, "TileCpuMulti"), (Glyphs.Gpu, "TileGpu"),
                                             (Glyphs.Ram, "TileMemRead"), (Glyphs.Ram, "TileMemLatency"), (Glyphs.Storage, "TileDiskSeq") })
        {
            var name = Ui.Text(key, 14);
            name.VerticalAlignment = VerticalAlignment.Center;
            preList.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Ui.Icon(glyph, 16, Palette.Dim), name } });
        }
        _preRun = Ui.Card(new StackPanel
        {
            Spacing = 16,
            Children = { Ui.Text("PerfPreTitle", 16, weight: FontWeight.Medium), preList, Ui.Text("PerfPreTime", 13, Palette.Muted) },
        });
        _tilesGrid = tiles;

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
        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,14,2*"), Margin = new Thickness(0, 12, 0, 0) };
        Grid.SetColumn(memCard, 2);
        cards.Children.Add(cpuCard);
        cards.Children.Add(memCard);

        _gpuAdapter.Foreground = Palette.Muted;
        _diskModel.Foreground = Palette.Muted;
        _vramStatus.Foreground = Palette.Muted;
        _vramButton = Ui.MakeButton("VramTest", "\uE9F5", "ghost");
        _vramButton.Click += async (_, _) => await VramTestAsync();
        var gpuCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CardTitle("SecGpuPerf", Glyphs.Gpu),
                _gpuAdapter,
                _gpuTable,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 8, 0, 0), Children = { _vramButton, _vramStatus } },
            },
        });
        var diskCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { CardTitle("SecDiskPerf", Glyphs.Storage), _diskModel, _diskTable },
        });
        var cards2 = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,14,2*"), Margin = new Thickness(0, 12, 0, 0) };
        Grid.SetColumn(diskCard, 2);
        cards2.Children.Add(gpuCard);
        cards2.Children.Add(diskCard);

        var note = Ui.Text("PerfNote", 12, Palette.Dim);
        note.Margin = new Thickness(2, 12, 0, 0);

        // ---------- Рейтинг ProLoot ----------
        _send = Ui.MakeButton("RatingSend", "\uE724", "ghost");
        _send.Click += async (_, _) => await SendAsync();
        _open = Ui.MakeButton("RatingOpen", "\uE8A7", "ghost");
        _open.Click += (_, _) => { if (_submission?.Url is string url) SensorService.OpenUrl(url); };
        _delete = Ui.MakeButton("RatingDelete", "\uE74D", "ghost");
        _delete.Click += async (_, _) => await DeleteAsync();
        var ratingLink = Ui.MakeButton("RatingPage", "\uE774", "pill");
        ratingLink.Click += (_, _) => SensorService.OpenUrl(RatingService.RatingPage);
        _rankStatus.Foreground = Palette.Muted;

        var rankTitle = Ui.Text("RatingTitle", 16, weight: FontWeight.Medium);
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
                _compare,
            },
        });
        rankCard.Margin = new Thickness(0, 12, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, options, _preRun, tiles, _progress, _thermal, cards, cards2, rankCard, note },
            },
        };

        _sensorTimer.Tick += async (_, _) => await PollSensorsAsync();
        _submission = RatingService.LoadLatest();
        Loc.Changed += RenderRating;
        AttachedToVisualTree += async (_, _) => await LoadCompareAsync();
        Loc.Changed += Render;
        Loc.Changed += RenderCompare;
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
        PerfResults.Gpu = null;
        PerfResults.GpuError = null;
        PerfResults.Vram = null;
        PerfResults.GpuLink = null;
        PerfResults.DiskLink = null;
        PerfResults.Disk = null;
        PerfResults.DiskError = null;
        PerfResults.RunId = null;
        PerfResults.Payload = null;
        _maxTemp = _maxPower = _maxClock = _maxGpuTemp = _maxGpuPower = _maxGpuClock = null;
        SetButton(running: true);
        _withGpu.IsEnabled = _withDisk.IsEnabled = false;
        var withGpu = _withGpu.IsChecked == true;
        var withDisk = _withDisk.IsChecked == true;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var threads = Environment.ProcessorCount;
        var steps = PerfBenchmark.CpuTests.Length * 2 + 4 + (withGpu ? 4 : 0) + (withDisk ? DiskBenchmark.Tests.Length * 2 : 0);
        _progress.Maximum = steps;
        _progress.Value = 0;
        _progress.IsVisible = true;
        Render();

        try
        {
            // Датчики нужны только для информации о нагреве; тест идёт и без них.
            await SensorService.Instance.OpenAsync();
            PerfResults.SensorsAvailable = SensorService.Instance.IsOpen;

            // Условия прогона: фоновая нагрузка, питание, схема электропитания
            Stage(Loc.T("PerfConditions"));
            var (idle, source, plan) = await Task.Run(() =>
                (RunInfo.MeasureCpuLoad(TimeSpan.FromSeconds(1.5)), RunInfo.PowerSource(), RunInfo.PowerPlan()), ct);
            PerfResults.IdleCpuLoad = idle;
            PerfResults.PowerSource = source;
            PerfResults.PowerPlan = plan;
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
            Render();

            // Видеокарта: ошибка не прерывает прогон (например, нет Direct3D 11)
            if (withGpu)
            {
                try
                {
                    // Под нагрузкой видеокарта выходит из энергосбережения — тогда видна реальная скорость шины
                    List<(string Name, BusLink Link)>? links = null;
                    PerfResults.Gpu = await Task.Run(() => GpuBenchmark.Run(id =>
                    {
                        if (id == "mandelbrot")
                            _ = Task.Run(async () => { await Task.Delay(1000); links = LinkInfo.AllGpus(); });
                        Dispatcher.UIThread.Post(() =>
                    {
                        Stage($"{Loc.T("SecGpuPerf")} · {Loc.T("Gpu_" + id)}");
                        _progress.Value++;
                    });
                    }, ct), ct);
                    if (links != null && PerfResults.Gpu is { } gr)
                        PerfResults.GpuLink = links.FirstOrDefault(l => string.Equals(l.Name, gr.Adapter.Name, StringComparison.OrdinalIgnoreCase)).Link
                                              ?? links.OrderByDescending(l => l.Link.CurGen).Select(l => l.Link).FirstOrDefault();
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { PerfResults.GpuError = ex.Message; }
                Render();
            }

            // Системный накопитель (методика disk-1, 1 ГиБ)
            if (withDisk)
            {
                try
                {
                    var root = SystemDrive;
                    const long size = 1L << 30;
                    if (new DriveInfo(root).AvailableFreeSpace < size + (256L << 20))
                        throw new IOException(Loc.T("BenchNoSpace"));
                    var collected = new BenchMeasure?[DiskBenchmark.Tests.Length, 2];
                    await Task.Run(() => DiskBenchmark.RunAsync(root, size, TimeSpan.FromSeconds(5),
                        prepare: p => Dispatcher.UIThread.Post(() => Stage($"{Loc.T("SecDiskPerf")} · {Loc.T("BenchPreparing")} {p * 100:0} %")),
                        running: (i, w) => Dispatcher.UIThread.Post(() =>
                        {
                            Stage($"{Loc.T("SecDiskPerf")} · {Loc.T(w ? "BenchWrite" : "BenchRead")} {DiskBenchmark.Tests[i].Id}");
                            _progress.Value++;
                        }),
                        result: (i, w, m) => collected[i, w ? 1 : 0] = m,
                        ct), ct);
                    var disks = await Task.Run(StorageService.Collect, ct);
                    var letter = root.TrimEnd('\\');
                    var sysDisk = disks.FirstOrDefault(x => x.Volumes.Contains(letter, StringComparer.OrdinalIgnoreCase));
                    var model = sysDisk?.Name;
                    PerfResults.DiskLink = sysDisk?.Link;
                    PerfResults.Disk = new DiskRun(model, (int)(size >> 20), collected);
                    DiskRunStore.Last = PerfResults.Disk;
                }
                catch (OperationCanceledException) { throw; }
                catch (UnauthorizedAccessException) { PerfResults.DiskError = Loc.T("BenchNoAccess"); }
                catch (Exception ex) { PerfResults.DiskError = ex.Message; }
                Render();
            }

            _status.Text = Loc.T("PerfDone");
            PerfResults.DurationSeconds = clock.Elapsed.TotalSeconds;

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
            PerfResults.MaxCpuClock = _maxClock;
            PerfResults.MaxGpuTemp = _maxGpuTemp;
            PerfResults.MaxGpuPower = _maxGpuPower;
            PerfResults.MaxGpuClock = _maxGpuClock;
            _withGpu.IsEnabled = Caps.GpuCompute;
            _withDisk.IsEnabled = Caps.DiskBench;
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

            // Частота ядер (без «эффективной» и частоты шины)
            var clockMax = cpu.Where(s => s.Type == SensorType.Clock && s.Value != null &&
                                          s.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) &&
                                          !s.Name.Contains("Effective", StringComparison.OrdinalIgnoreCase) &&
                                          !s.Name.Contains("Average", StringComparison.OrdinalIgnoreCase))
                              .Select(s => s.Value).Max();
            if (clockMax is float cl) _maxClock = Math.Max(_maxClock ?? cl, cl);

            // Видеокарты
            var gpu = data.Where(h => h.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuApple)
                          .SelectMany(h => h.Sensors).Where(s => s.Value != null).ToList();
            var gTemp = gpu.Where(s => s.Type == SensorType.Temperature && !SensorNames.IsThreshold(s.Name) &&
                                       !s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) &&
                                       !s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                           .Select(s => s.Value).Max();
            var gPower = gpu.Where(s => s.Type == SensorType.Power).Select(s => s.Value).Max();
            var gClock = gpu.Where(s => s.Type == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                            .Select(s => s.Value).Max();
            if (gTemp is float gt) _maxGpuTemp = Math.Max(_maxGpuTemp ?? gt, gt);
            if (gPower is float gp) _maxGpuPower = Math.Max(_maxGpuPower ?? gp, gp);
            if (gClock is float gc) _maxGpuClock = Math.Max(_maxGpuClock ?? gc, gc);
            RenderThermal();
        }
        catch { /* датчики не критичны */ }
        finally { _sensorBusy = false; }
    }

    // ---------- Отображение ----------

    private UniformGrid _tilesGrid = null!;
    private Border _preRun = null!;

    private void Render()
    {
        var c = CultureInfo.CurrentCulture;
        var threads = Environment.ProcessorCount;

        bool any = PerfResults.CpuSingle != null || PerfResults.CpuMulti != null || PerfResults.Gpu != null
                   || PerfResults.Memory != null || PerfResults.Disk != null || _cts != null;
        _tilesGrid.IsVisible = any;
        _preRun.IsVisible = !any;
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
            Cell(Loc.T("TotalScore"), Palette.Text, bold: true),
            Cell(PerfResults.CpuSingle is double ts ? ts.ToString("N0", c) : "—", Palette.Text, true, true),
            Cell(PerfResults.CpuMulti is double tm ? tm.ToString("N0", c) : "—", Palette.Text, true, true),
            Cell(PerfResults.CpuSingle is double a && PerfResults.CpuMulti is double b && a > 0 ? $"×{b / a:0.0}" : "—", Palette.Purple, true));

        // Таблица памяти
        _memTable.Children.Clear();
        _memTable.RowDefinitions.Clear();
        var mem = PerfResults.Memory;
        string Gbs(double? gbs) => gbs is double gv ? $"{gv.ToString("0.0", c)} {Loc.T("UnitGBsLong")}" : "—";
        AddRow(_memTable, 0, Cell(Loc.T("MemRead"), Palette.Muted), Cell(Gbs(mem?.ReadGBs), Palette.Text, true));
        AddRow(_memTable, 1, Cell(Loc.T("MemWrite"), Palette.Muted), Cell(Gbs(mem?.WriteGBs), Palette.Text, true));
        AddRow(_memTable, 2, Cell(Loc.T("MemCopy"), Palette.Muted), Cell(Gbs(mem?.CopyGBs), Palette.Text, true));
        AddRow(_memTable, 3, Cell(Loc.T("MemLatency"), Palette.Muted),
            Cell(mem != null ? $"{mem.LatencyNs.ToString("0.0", c)} {Loc.T("UnitNs")}" : "—", Palette.Text, true));

        // Видеокарта
        var g = PerfResults.Gpu;
        _tileGpu.Text = g != null ? g.Score.ToString("N0", c) : "—";
        _tileGpuSub.Text = Loc.T("PointsUnit");
        _gpuAdapter.Text = g != null
            ? $"{g.Adapter.Name} · {(g.Adapter.DedicatedBytes >> 20).ToString("N0", c)} {Loc.T("UnitMB")}" +
              (PerfResults.GpuLink is { } gl ? $" · {gl.Text(Loc.T("LinkSupports"))} {Loc.T("LinkUnderLoad")}" : "")
            : PerfResults.GpuError != null ? $"{Loc.T("GpuError")}: {PerfResults.GpuError}" : Loc.T("GpuNotRun");
        _gpuTable.Children.Clear();
        _gpuTable.RowDefinitions.Clear();
        AddRow(_gpuTable, 0, Head(""), Head(Loc.T("GpuValue"), true), Head(Loc.T("PointsUnit"), true));
        int grow = 1;
        foreach (var id in new[] { "fp32", "int32", "memory", "mandelbrot" })
        {
            var r = g?.Subtests.FirstOrDefault(x => x.Id == id);
            AddRow(_gpuTable, grow++,
                Cell(Loc.T("Gpu_" + id), Palette.Muted),
                Cell(r != null ? $"{r.Value.ToString(r.Value >= 100 ? "N0" : "0.00", c)} {r.Unit}" : "—", Palette.Text, true),
                Cell(r != null ? r.Score.ToString("N0", c) : "—", Palette.Text, true));
        }
        AddRow(_gpuTable, grow,
            Cell(Loc.T("TotalScore"), Palette.Text, bold: true),
            Cell("", Palette.Text),
            Cell(g != null ? g.Score.ToString("N0", c) : "—", Palette.Text, true, true));
        _vramButton.IsEnabled = _cts == null && !_vramRunning && Caps.GpuCompute;
        if (!_vramRunning)
            _vramStatus.Text = PerfResults.Vram is { } vr
                ? vr.Passed
                    ? string.Format(Loc.T("VramOkFmt"), vr.TestedMb.ToString("N0", c), vr.Passes)
                    : string.Format(Loc.T("VramBadFmt"), vr.Errors.ToString("N0", c), vr.TestedMb.ToString("N0", c))
                : Loc.T("VramHint");
        _vramStatus.Foreground = PerfResults.Vram is { Passed: false } ? new SolidColorBrush(Palette.BadColor)
            : PerfResults.Vram is { Passed: true } ? new SolidColorBrush(Palette.GoodColor) : Palette.Muted;

        // Накопитель
        var disk = PerfResults.Disk;
        var seq = disk?.Results[0, 0];
        _tileDisk.Text = seq != null ? seq.MBps.ToString("N0", c) : "—";
        _tileDiskSub.Text = $"{Loc.T("UnitMBsLong")} · SEQ1M Q8T1";
        _diskModel.Text = disk != null
            ? $"{Caps.MountLabel(SystemDrive)} · {disk.DiskModel ?? Loc.T("Unknown")} · {disk.FileSizeMiB} MiB" +
              (PerfResults.DiskLink is { } dl ? $" · {dl.Text(Loc.T("LinkSupports"))}" : "")
            : PerfResults.DiskError != null ? $"{Loc.T("BenchError")}: {PerfResults.DiskError}" : Loc.T("DiskNotRun");
        _diskTable.Children.Clear();
        _diskTable.RowDefinitions.Clear();
        AddRow(_diskTable, 0, Head(""), Head(Loc.T("BenchRead"), true), Head(Loc.T("BenchWrite"), true));
        for (int i = 0; i < DiskBenchmark.Tests.Length; i++)
        {
            var rr = disk?.Results[i, 0];
            var ww = disk?.Results[i, 1];
            string Mb(BenchMeasure? m) => m == null ? "—" : m.MBps.ToString(m.MBps >= 100 ? "N0" : "N2", c);
            AddRow(_diskTable, i + 1,
                Cell(DiskBenchmark.Tests[i].Id, Palette.Muted),
                Cell(Mb(rr), Palette.Text, true),
                Cell(Mb(ww), Palette.Text, true));
        }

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
        var clockMax = _cts != null ? _maxClock : PerfResults.MaxCpuClock;
        if (clockMax is float cl) parts.Add($"{Loc.T("MaxCoreClock")}: {cl.ToString("0", c)} {Loc.T("UnitMHz")}");
        var gTemp = _cts != null ? _maxGpuTemp : PerfResults.MaxGpuTemp;
        var gPower = _cts != null ? _maxGpuPower : PerfResults.MaxGpuPower;
        if (gTemp is float gt) parts.Add($"{Loc.T("MaxGpuTemp")}: {gt.ToString("0", c)} °C");
        if (gPower is float gp) parts.Add($"{Loc.T("MaxCpuPower")}: {gp.ToString("0", c)} {Loc.T("UnitW")}");
        _thermal.Text = string.Join("   ·   ", parts);
        _thermal.IsVisible = parts.Count > 0;
    }

    private static string SystemDrive => Caps.SystemMount;

    /// <summary>Проверка видеопамяти на ошибки (отдельно от прогона, около минуты).</summary>
    private async Task VramTestAsync()
    {
        if (_vramRunning || _cts != null) return;
        _vramRunning = true;
        _vramButton.IsEnabled = false;
        _start.IsEnabled = false;
        _vramStatus.Foreground = Palette.Muted;
        try
        {
            var result = await Task.Run(() => GpuBenchmark.TestVram(p => Dispatcher.UIThread.Post(() =>
                _vramStatus.Text = string.Format(Loc.T("VramProgressFmt"), p * 100)), CancellationToken.None));
            PerfResults.Vram = result;
            // В ещё не отправленный результат прогона проверка попадёт автоматически.
        }
        catch (Exception ex)
        {
            _vramRunning = false;
            Render();
            _vramStatus.Text = $"{Loc.T("GpuError")}: {ex.Message}";
            _vramStatus.Foreground = new SolidColorBrush(Palette.BadColor);
            _start.IsEnabled = true;
            return;
        }
        _vramRunning = false;
        _start.IsEnabled = true;
        Render();
    }

    // ---------- Рейтинг ProLoot ----------

    private static Control Spaced(Control c)
    {
        c.Margin = new Thickness(0, 0, 12, 8);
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
                    var data = new PerfRunData(runId, PerfResults.FinishedAt, PerfResults.DurationSeconds, cpu,
                        PerfResults.CpuSingle, PerfResults.CpuMulti, Environment.ProcessorCount,
                        PerfResults.MaxCpuTemp, PerfResults.MaxCpuPower, PerfResults.MaxCpuClock, PerfResults.Memory,
                        PerfResults.Gpu, PerfResults.Vram, PerfResults.MaxGpuTemp, PerfResults.MaxGpuPower, PerfResults.MaxGpuClock,
                        PerfResults.Disk ?? DiskRunStore.Last, PerfResults.IdleCpuLoad, PerfResults.PowerSource, PerfResults.PowerPlan,
                        PerfResults.SensorsAvailable,
                        PerfResults.GpuLink);
                    return RatingService.BuildPayload(data, disks, checks, lang);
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
                    _ = LoadCompareAsync();
                    break;
                case SubmitState.PendingReview:
                    _submission = outcome.Submission;
                    _retryPending = false;
                    _rankStatus.Text = Loc.T("RatingPending");
                    _ = LoadCompareAsync();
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

    private List<CompareComponent>? _compareData;

    /// <summary>Загрузить сравнение с другими (если сайт уже поддерживает).</summary>
    private async Task LoadCompareAsync()
    {
        if (_submission is not { Deleted: false, Id: string id }) { _compare.IsVisible = false; return; }
        _compareData = await RatingService.CompareAsync(id);
        RenderCompare();
    }

    private static (string Label, string Unit, bool LowerIsBetter, bool Neutral) MetricInfo(string key) => key switch
    {
        "cpu.multi" => (Loc.T("TileCpuMulti"), Loc.T("PointsUnit"), false, false),
        "cpu.single" => (Loc.T("TileCpuSingle"), Loc.T("PointsUnit"), false, false),
        "gpu.score" => (Loc.T("TileGpu"), Loc.T("PointsUnit"), false, false),
        "gpu.fp32_tflops" => (Loc.T("Gpu_fp32"), "TFLOPS", false, false),
        "gpu.memory_gbs" => (Loc.T("Gpu_memory"), "GB/s", false, false),
        "memory.read_gbs" => (Loc.T("MemRead"), Loc.T("UnitGBsLong"), false, false),
        "memory.write_gbs" => (Loc.T("MemWrite"), Loc.T("UnitGBsLong"), false, false),
        "memory.latency_ns" => (Loc.T("MemLatency"), Loc.T("UnitNs"), true, false),
        "storage.seq1m_q8t1_read_mbs" => ("SEQ1M Q8T1 · " + Loc.T("BenchRead"), Loc.T("UnitMBsLong"), false, false),
        "storage.seq1m_q8t1_write_mbs" => ("SEQ1M Q8T1 · " + Loc.T("BenchWrite"), Loc.T("UnitMBsLong"), false, false),
        "storage.rnd4k_q1t1_read_mbs" => ("RND4K Q1T1 · " + Loc.T("BenchRead"), Loc.T("UnitMBsLong"), false, false),
        "storage.rnd4k_q1t1_write_mbs" => ("RND4K Q1T1 · " + Loc.T("BenchWrite"), Loc.T("UnitMBsLong"), false, false),
        _ when key.EndsWith("max_power_w") => (Loc.T("CmpPower"), Loc.T("UnitW"), false, true),
        _ when key.EndsWith("max_temp_c") => (Loc.T("CmpTemp"), "°C", false, true),
        _ => (key, "", false, true),
    };

    private void RenderCompare()
    {
        _compare.Children.Clear();
        if (_compareData == null || _compareData.Count == 0 || _submission is { Deleted: true })
        {
            _compare.IsVisible = false;
            return;
        }
        _compare.IsVisible = true;
        var c = CultureInfo.CurrentCulture;
        var title = Ui.Text("CmpTitle", 15, weight: FontWeight.Medium);
        title.Margin = new Thickness(0, 12, 0, 0);
        _compare.Children.Add(title);

        foreach (var comp in _compareData)
        {
            var head = new TextBlock
            {
                Text = comp.Samples > 0
                    ? $"{comp.Model} · {string.Format(Loc.T("CmpSamplesFmt"), comp.Samples)}" +
                      (comp.Percentile is double pc ? $" · {string.Format(Loc.T("CmpPercentileFmt"), pc.ToString("0", c))}" : "")
                    : $"{comp.Model} · {Loc.T("CmpNoOthers")}",
                FontSize = 13,
                FontWeight = FontWeight.Medium,
                Foreground = Palette.Purple,
                Margin = new Thickness(0, 8, 0, 2),
                TextWrapping = TextWrapping.Wrap,
            };
            _compare.Children.Add(head);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,150,190,100") };
            AddRow(grid, 0, Head(""), Head(Loc.T("CmpYours"), true), Head(Loc.T("CmpOthers"), true), Head(Loc.T("CmpDiff"), true));
            int row = 1;
            foreach (var m in comp.Metrics)
            {
                var (label, unit, lower, neutral) = MetricInfo(m.Key);
                string F(double? v) => v is double x ? $"{x.ToString(x >= 100 ? "N0" : "0.##", c)} {unit}".Trim() : "—";
                string diffText = "—";
                IBrush diffBrush = Palette.Muted;
                if (m.Yours is double y && m.Others is double o && o != 0)
                {
                    var diff = (y - o) / o * 100;
                    diffText = $"{(diff >= 0 ? "+" : "")}{diff.ToString("0.#", c)} %";
                    if (!neutral && Math.Abs(diff) >= 1)
                    {
                        var better = lower ? diff < 0 : diff > 0;
                        diffBrush = new SolidColorBrush(better ? Palette.GoodColor : Palette.WarnColor);
                    }
                }
                AddRow(grid, row++,
                    Cell(label, Palette.Muted),
                    Cell(F(m.Yours), Palette.Text, true, true),
                    Cell(F(m.Others), Palette.Text, true),
                    Cell(diffText, diffBrush, true));
            }
            _compare.Children.Add(grid);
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
        if (outcome.State == SubmitState.Deleted) _compare.IsVisible = false;
        _rankStatus.Text = outcome.State switch
        {
            SubmitState.Deleted => Loc.T("RatingDeleted"),
            SubmitState.NetworkError => $"{Loc.T("RatingNetwork")} ({outcome.Error})",
            _ => $"{Loc.T("RatingDeleteFailed")}: {outcome.Error}",
        };
        RenderRating();
    }

    // ---------- Элементы ----------

    private static TextBlock Big() => new() { FontSize = 32, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono };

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
        card.Margin = new Thickness(6, 0, 6, 12);
        card.Padding = new Thickness(16, 12);
        return card;
    }

    private static Control CardTitle(string key, string glyph)
    {
        var title = Ui.Text(key, 16, weight: FontWeight.Medium);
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
        FontWeight = bold ? FontWeight.Medium : FontWeight.Normal,
        TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
        Margin = new Thickness(0, 4),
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
