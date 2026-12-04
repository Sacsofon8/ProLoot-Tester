using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Итог последнего стресс-теста (для отчёта).</summary>
public sealed record StressSummary(string Mode, double Seconds, bool Stable, List<string> Findings);

public static class StressResults
{
    public static StressSummary? Last;
}

/// <summary>Раздел «Стресс-тесты»: процессор, память, видеокарта, вся система.</summary>
public sealed class StressPage : UserControl
{
    private enum Mode { Cpu, Ram, Gpu, System }

    private static readonly (Mode Mode, string Title, string Desc, string Glyph)[] Modes =
    [
        (Mode.Cpu, "StressCpu", "StressCpuDesc", Glyphs.Cpu),
        (Mode.Ram, "StressRam", "StressRamDesc", Glyphs.Ram),
        (Mode.Gpu, "StressGpu", "StressGpuDesc", Glyphs.Gpu),
        (Mode.System, "StressSystem", "StressSystemDesc", Glyphs.Computer),
    ];

    private static readonly int[] DurationsMin = [5, 10, 15, 30, 60, 0];

    private const float CpuTempLimit = 100, GpuTempLimit = 95;

    private readonly List<RadioButton> _modeButtons = [];
    private readonly ComboBox _duration = new() { MinWidth = 170 };
    private readonly CheckBox _overheat = new() { IsChecked = true };
    private readonly Button _start;
    private readonly TextBlock _status = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, 0, 0, 14), IsVisible = false };

    private readonly TextBlock _cpuTemp = Widgets.Big(), _cpuPower = Widgets.Big(), _cpuClock = Widgets.Big(), _cpuLoad = Widgets.Big();
    private readonly TextBlock _gpuTemp = Widgets.Big(), _gpuPower = Widgets.Big(), _gpuClock = Widgets.Big(), _gpuLoad = Widgets.Big();
    private readonly TextBlock _cpuTempSub = Widgets.Small(), _cpuPowerSub = Widgets.Small(), _cpuClockSub = Widgets.Small(), _cpuLoadSub = Widgets.Small();
    private readonly TextBlock _gpuTempSub = Widgets.Small(), _gpuPowerSub = Widgets.Small(), _gpuClockSub = Widgets.Small(), _gpuLoadSub = Widgets.Small();
    private readonly Sparkline _sCpuTemp = new(180), _sCpuPower = new(180), _sCpuClock = new(180), _sGpuTemp = new(180), _sGpuPower = new(180), _sGpuClock = new(180);

    private readonly Grid _live = new();
    private readonly Grid _result = new();
    private readonly Border _verdict = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _verdictText = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Border _resultCard;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    // Текущий прогон
    private CancellationTokenSource? _cts;
    private Mode _mode;
    private TimeSpan? _limit;
    private readonly Stopwatch _clock = new();
    private CpuStress? _cpu;
    private MemoryStress? _ram;
    private Task? _gpuTask;
    private string? _gpuName;
    private long _gpuDone, _gpuErrors;
    private string? _stopReason, _error;
    private bool _busy;
    private float? _maxCpuTemp, _maxCpuPower, _maxGpuTemp, _maxGpuPower;
    private readonly List<(double T, float? Cpu, float? Gpu)> _clocks = [];

    public StressPage()
    {
        _status.Foreground = Palette.Muted;
        _progress.Foreground = Palette.Accent;

        _start = Ui.MakeButton("StressStart", "", "accent");
        _start.VerticalAlignment = VerticalAlignment.Center;
        _start.Click += async (_, _) => await ToggleAsync();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        DockPanel.SetDock(_start, Dock.Right);
        header.Children.Add(_start);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { Ui.IconBadge(Glyphs.Stress, 44), Ui.PageTitle("NavStress", "StressSubtitle") },
        });

        // Выбор теста
        var modes = new UniformGrid { Columns = 4, Margin = new Thickness(-7, 0, -7, 6) };
        foreach (var m in Modes)
        {
            var title = Ui.Text(m.Title, 15, weight: FontWeight.SemiBold);
            var desc = Ui.Text(m.Desc, 12, Palette.Muted);
            var rb = new RadioButton
            {
                GroupName = "stress-mode",
                IsChecked = m.Mode == Mode.Cpu,
                Tag = m.Mode,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Ui.Icon(m.Glyph, 16, Palette.Accent), title } },
                        desc,
                    },
                },
            };
            _modeButtons.Add(rb);
            var card = Ui.Card(rb);
            card.Margin = new Thickness(7, 0, 7, 8);
            card.Padding = new Thickness(14, 12);
            modes.Children.Add(card);
        }

        // Параметры
        var durLabel = Ui.Text("StressDuration", 13, Palette.Muted);
        durLabel.VerticalAlignment = VerticalAlignment.Center;
        _overheat.Content = new TextBlock { FontSize = 13 };
        FillDuration();
        var options = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(2, 6, 0, 16),
            Children = { durLabel, _duration, _overheat },
        };

        // Датчики
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-7, 0, -7, 0) };
        _sGpuTemp.SetColor(Color.Parse("#C3A6DB"));
        _sGpuPower.SetColor(Color.Parse("#C3A6DB"));
        _sGpuClock.SetColor(Color.Parse("#C3A6DB"));
        tiles.Children.Add(Widgets.Tile("StressCpuTemp", _cpuTemp, _cpuTempSub, _sCpuTemp));
        tiles.Children.Add(Widgets.Tile("StressCpuPower", _cpuPower, _cpuPowerSub, _sCpuPower));
        tiles.Children.Add(Widgets.Tile("StressCpuClock", _cpuClock, _cpuClockSub, _sCpuClock));
        tiles.Children.Add(Widgets.Tile("StressCpuLoad", _cpuLoad, _cpuLoadSub));
        tiles.Children.Add(Widgets.Tile("StressGpuTemp", _gpuTemp, _gpuTempSub, _sGpuTemp));
        tiles.Children.Add(Widgets.Tile("StressGpuPower", _gpuPower, _gpuPowerSub, _sGpuPower));
        tiles.Children.Add(Widgets.Tile("StressGpuClock", _gpuClock, _gpuClockSub, _sGpuClock));
        tiles.Children.Add(Widgets.Tile("StressGpuLoad", _gpuLoad, _gpuLoadSub));

        var liveCard = Ui.Card(new StackPanel { Spacing = 8, Children = { Widgets.CardTitle("StressProgress", ""), _status, _live } });
        _verdict.Child = _verdictText;
        _resultCard = Ui.Card(new StackPanel { Spacing = 10, Children = { Widgets.CardTitle("StressResult", ""), _verdict, _result } });
        _resultCard.Margin = new Thickness(0, 14, 0, 0);
        _resultCard.IsVisible = false;

        var note = Ui.Text("StressNote", 12, Palette.Dim);
        note.Margin = new Thickness(2, 14, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Children = { header, modes, options, _progress, tiles, liveCard, _resultCard, note },
            },
        };

        _timer.Tick += async (_, _) => await TickAsync();
        Loc.Changed += () => { FillDuration(); Render(); RenderResult(); };
        AttachedToVisualTree += async (_, _) =>
        {
            await SensorService.Instance.OpenAsync();
            if (_cts == null) { _timer.Start(); } // показывать датчики и без теста
        };
        DetachedFromVisualTree += (_, _) => { if (_cts == null) _timer.Stop(); };
        Render();
    }

    private void FillDuration()
    {
        var index = _duration.SelectedIndex;
        _duration.Items.Clear();
        foreach (var m in DurationsMin)
            _duration.Items.Add(new ComboBoxItem { Content = m == 0 ? Loc.T("StressUnlimited") : $"{m} {Loc.T("UnitMin")}" });
        _duration.SelectedIndex = index < 0 ? 1 : index; // по умолчанию 10 минут
        if (_overheat.Content is TextBlock tb)
            tb.Text = string.Format(Loc.T("StressOverheatFmt"), CpuTempLimit, GpuTempLimit);
    }

    private Mode SelectedMode => _modeButtons.FirstOrDefault(b => b.IsChecked == true)?.Tag is Mode m ? m : Mode.Cpu;

    // ---------- Запуск ----------

    private async Task ToggleAsync()
    {
        if (_cts != null)
        {
            _stopReason ??= "user";
            _cts.Cancel();
            return;
        }

        _mode = SelectedMode;
        var minutes = DurationsMin[Math.Clamp(_duration.SelectedIndex, 0, DurationsMin.Length - 1)];
        _limit = minutes > 0 ? TimeSpan.FromMinutes(minutes) : null;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _stopReason = _error = null;
        _cpu = null;
        _ram = null;
        _gpuTask = null;
        _gpuName = null;
        _gpuDone = _gpuErrors = 0;
        _maxCpuTemp = _maxCpuPower = _maxGpuTemp = _maxGpuPower = null;
        _clocks.Clear();
        _clock.Reset();
        foreach (var s in new[] { _sCpuTemp, _sCpuPower, _sCpuClock, _sGpuTemp, _sGpuPower, _sGpuClock }) s.Clear();
        _resultCard.IsVisible = false;
        SetRunning(true);

        try
        {
            await SensorService.Instance.OpenAsync();
            var threads = Environment.ProcessorCount;

            if (_mode == Mode.Ram)
            {
                _status.Text = Loc.T("StressAllocating") + "…";
                _ram = new MemoryStress();
                var ram = _ram;
                await Task.Run(() => ram.Start(MemoryStress.PlanBytes(0.85), threads, ct), ct);
            }
            if (_mode is Mode.Cpu or Mode.System)
            {
                _cpu = new CpuStress();
                // Во «всей системе» один поток оставляем драйверу видеокарты
                _cpu.Start(_mode == Mode.System ? Math.Max(1, threads - 1) : threads, 1.0, ct);
            }
            if (_mode is Mode.Gpu or Mode.System)
            {
                _gpuTask = Task.Run(() => GpuBenchmark.Stress(1.0, (name, done, errors) =>
                {
                    _gpuName = name;
                    Interlocked.Exchange(ref _gpuDone, done);
                    Interlocked.Exchange(ref _gpuErrors, errors);
                }, ct), ct);
            }

            _clock.Restart();
            _progress.IsVisible = _limit != null;
            _timer.Start();
            await TickAsync();

            // Ждём окончания времени или остановки
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(250);
                if (_limit is TimeSpan l && _clock.Elapsed >= l) { _stopReason = "done"; break; }
                if (_gpuTask is { IsFaulted: true } g)
                {
                    _error = g.Exception?.InnerException?.Message ?? g.Exception?.Message;
                    _stopReason = "error";
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (OutOfMemoryException) { _error = Loc.T("StressNoMemory"); _stopReason = "error"; }
        catch (Exception ex) { _error = ex.Message; _stopReason = "error"; }
        finally
        {
            _cts.Cancel();
            _clock.Stop();
            var cpu = _cpu;
            var ram = _ram;
            await Task.Run(() => { cpu?.Join(); ram?.Join(); });
            if (_gpuTask != null)
            {
                try { await _gpuTask; }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _error ??= ex.InnerException?.Message ?? ex.Message; _stopReason = "error"; }
            }
            _cts.Dispose();
            _cts = null;
            SetRunning(false);
            _progress.IsVisible = false;
            Render();
            RenderResult();
        }
    }

    private void SetRunning(bool running)
    {
        if (((StackPanel)_start.Content!).Children[1] is TextBlock label)
            label.Text = Loc.T(running ? "StressStop" : "StressStart");
        foreach (var b in _modeButtons) b.IsEnabled = !running;
        _duration.IsEnabled = _overheat.IsEnabled = !running;
    }

    // ---------- Датчики ----------

    private async Task TickAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            LiveSnapshot? snap = null;
            if (SensorService.Instance.IsOpen)
                snap = await Task.Run(() => LiveSnapshot.From(SensorService.Instance.Read()));

            var running = _cts != null;
            if (snap != null)
            {
                Show(_cpuTemp, _sCpuTemp, snap.CpuTemp, "0", running);
                Show(_cpuPower, _sCpuPower, snap.CpuPower, "0", running);
                Show(_cpuClock, _sCpuClock, snap.CpuClock, "0", running);
                _cpuLoad.Text = snap.CpuLoad is float cl ? $"{cl:0} %" : "—";
                Show(_gpuTemp, _sGpuTemp, snap.GpuTemp, "0", running);
                Show(_gpuPower, _sGpuPower, snap.GpuPower, "0", running);
                Show(_gpuClock, _sGpuClock, snap.GpuClock, "0", running);
                _gpuLoad.Text = snap.GpuLoad is float gl ? $"{gl:0} %" : "—";

                if (running && _clock.IsRunning)
                {
                    Max(ref _maxCpuTemp, snap.CpuTemp);
                    Max(ref _maxCpuPower, snap.CpuPower);
                    Max(ref _maxGpuTemp, snap.GpuTemp);
                    Max(ref _maxGpuPower, snap.GpuPower);
                    _clocks.Add((_clock.Elapsed.TotalSeconds, snap.CpuClock, snap.GpuClock));

                    if (_overheat.IsChecked == true &&
                        (snap.CpuTemp >= CpuTempLimit || snap.GpuTemp >= GpuTempLimit) && _cts is { } cts)
                    {
                        _stopReason = "overheat";
                        cts.Cancel();
                    }
                }
            }
            else
            {
                foreach (var tb in new[] { _cpuTemp, _cpuPower, _cpuClock, _cpuLoad, _gpuTemp, _gpuPower, _gpuClock, _gpuLoad }) tb.Text = "—";
            }
            Render();
        }
        catch { /* датчики не критичны */ }
        finally { _busy = false; }
    }

    private static void Max(ref float? max, float? v)
    {
        if (v is float x) max = Math.Max(max ?? x, x);
    }

    private static void Show(TextBlock tb, Sparkline spark, float? v, string fmt, bool push)
    {
        tb.Text = v is float x ? x.ToString(fmt, CultureInfo.CurrentCulture) : "—";
        if (v is float y && push) spark.Push(y);
    }

    // ---------- Отображение ----------

    private void Render()
    {
        var c = CultureInfo.CurrentCulture;
        _cpuTempSub.Text = Sub("°C", _maxCpuTemp);
        _cpuPowerSub.Text = Sub(Loc.T("UnitW"), _maxCpuPower);
        _cpuClockSub.Text = $"{Loc.T("UnitMHz")} · {Loc.T("StressAvgCores")}";
        _cpuLoadSub.Text = Loc.T("StressLoadSub");
        _gpuTempSub.Text = Sub("°C", _maxGpuTemp);
        _gpuPowerSub.Text = Sub(Loc.T("UnitW"), _maxGpuPower);
        _gpuClockSub.Text = Loc.T("UnitMHz");
        _gpuLoadSub.Text = Loc.T("StressLoadSub");

        if (_cts == null && !_clock.IsRunning && _clock.Elapsed == TimeSpan.Zero)
        {
            _status.Text = Loc.T(SensorService.Instance.IsOpen ? "StressIdle" : "StressNoSensors");
            Widgets.Rows(_live, []);
            return;
        }

        var elapsed = _clock.Elapsed;
        var rows = new List<(string, string, Color?)>
        {
            (Loc.T("StressElapsed"), Widgets.Clock(elapsed) + (_limit is TimeSpan l ? $" / {Widgets.Clock(l)}" : ""), null),
        };
        if (_limit is TimeSpan lim)
            _progress.Value = Math.Min(1, elapsed.TotalSeconds / lim.TotalSeconds);

        if (_cpu != null)
            rows.Add((Loc.T("StressCpuChecks"), string.Format(Loc.T("StressChecksFmt"), _cpu.Iterations.ToString("N0", c), _cpu.Errors.ToString("N0", c)),
                _cpu.Errors > 0 ? Palette.BadColor : null));
        if (_ram != null)
            rows.Add((Loc.T("StressRamChecks"), string.Format(Loc.T("StressRamFmt"), (_ram.AllocatedMb / 1024.0).ToString("0.0", c), _ram.Passes.ToString("0.0", c), _ram.Errors.ToString("N0", c)),
                _ram.Errors > 0 ? Palette.BadColor : null));
        if (_mode is Mode.Gpu or Mode.System && (_gpuTask != null || _gpuName != null))
            rows.Add((_gpuName ?? Loc.T("StressGpu"), string.Format(Loc.T("StressChecksFmt"), Interlocked.Read(ref _gpuDone).ToString("N0", c), Interlocked.Read(ref _gpuErrors).ToString("N0", c)),
                Interlocked.Read(ref _gpuErrors) > 0 ? Palette.BadColor : null));
        Widgets.Rows(_live, rows);

        if (_cts != null)
            _status.Text = Loc.T("StressRunning");
    }

    private static string Sub(string unit, float? max) =>
        max is float m ? $"{unit} · {Loc.T("StressMax")} {m:0}" : unit;

    /// <summary>Средняя частота за интервал времени теста.</summary>
    private double? AvgClock(Func<(double T, float? Cpu, float? Gpu), float?> pick, double from, double to)
    {
        var v = _clocks.Where(x => x.T >= from && x.T <= to).Select(pick).Where(x => x > 0).Select(x => (double)x!.Value).ToList();
        return v.Count >= 5 ? v.Average() : null;
    }

    private void RenderResult()
    {
        if (_clock.Elapsed == TimeSpan.Zero || _cts != null) return;
        var c = CultureInfo.CurrentCulture;
        var secs = _clock.Elapsed.TotalSeconds;
        var findings = new List<(string Text, int Level)>(); // 0 — хорошо, 1 — внимание, 2 — плохо

        long cpuErr = _cpu?.Errors ?? 0, ramErr = _ram?.Errors ?? 0, gpuErr = Interlocked.Read(ref _gpuErrors);
        if (cpuErr > 0) findings.Add((string.Format(Loc.T("StressFindCpuErr"), cpuErr), 2));
        if (ramErr > 0) findings.Add((string.Format(Loc.T("StressFindRamErr"), ramErr), 2));
        if (gpuErr > 0) findings.Add((string.Format(Loc.T("StressFindGpuErr"), gpuErr), 2));
        if (_stopReason == "overheat") findings.Add((Loc.T("StressFindOverheat"), 2));
        if (_stopReason == "error") findings.Add(($"{Loc.T("StressFindError")}: {_error}", 2));

        if (_maxCpuTemp >= 95 && _stopReason != "overheat") findings.Add((string.Format(Loc.T("StressFindHotCpu"), _maxCpuTemp), 1));
        if (_maxGpuTemp >= 88 && _stopReason != "overheat") findings.Add((string.Format(Loc.T("StressFindHotGpu"), _maxGpuTemp), 1));

        // Троттлинг: частота в начале нагрузки (10–40 с) против последней минуты
        double? cpuStart = null, cpuEnd = null, gpuStart = null, gpuEnd = null;
        if (secs >= 120)
        {
            cpuStart = AvgClock(x => x.Cpu, 10, 40);
            cpuEnd = AvgClock(x => x.Cpu, secs - 60, secs);
            gpuStart = AvgClock(x => x.Gpu, 10, 40);
            gpuEnd = AvgClock(x => x.Gpu, secs - 60, secs);
            if (_mode is Mode.Cpu or Mode.System && cpuStart > 0 && cpuEnd < cpuStart * 0.9)
                findings.Add((string.Format(Loc.T("StressFindThrottleCpu"), (1 - cpuEnd!.Value / cpuStart.Value) * 100), 1));
            if (_mode is Mode.Gpu or Mode.System && gpuStart > 0 && gpuEnd < gpuStart * 0.9)
                findings.Add((string.Format(Loc.T("StressFindThrottleGpu"), (1 - gpuEnd!.Value / gpuStart.Value) * 100), 1));
        }

        var level = findings.Count == 0 ? 0 : findings.Max(f => f.Level);
        string verdict;
        Color color;
        if (level == 2) { verdict = Loc.T("StressVerdictBad"); color = Palette.BadColor; }
        else if (level == 1) { verdict = Loc.T("StressVerdictWarn"); color = Palette.WarnColor; }
        else if (secs < 300) { verdict = Loc.T("StressVerdictShort"); color = Palette.WarnColor; }
        else { verdict = Loc.T("StressVerdictGood"); color = Palette.GoodColor; }
        _verdict.Background = Palette.Chip(color);
        _verdictText.Foreground = new SolidColorBrush(color);
        _verdictText.Text = verdict;

        var rows = new List<(string, string, Color?)>
        {
            (Loc.T("StressMode"), Loc.T(Modes.First(m => m.Mode == _mode).Title), null),
            (Loc.T("StressElapsed"), Widgets.Clock(_clock.Elapsed), null),
        };
        foreach (var f in findings)
            rows.Add((Loc.T(f.Level == 2 ? "StressProblem" : "StressAttention"), f.Text, f.Level == 2 ? Palette.BadColor : Palette.WarnColor));
        if (_maxCpuTemp != null || _maxCpuPower != null)
            rows.Add((Loc.T("StressCpuMax"), $"{Fmt(_maxCpuTemp, "°C")} · {Fmt(_maxCpuPower, Loc.T("UnitW"))}", null));
        if (cpuStart != null && cpuEnd != null)
            rows.Add((Loc.T("StressCpuClocks"), $"{cpuStart.Value.ToString("N0", c)} → {cpuEnd.Value.ToString("N0", c)} {Loc.T("UnitMHz")}", null));
        if (_maxGpuTemp != null || _maxGpuPower != null)
            rows.Add((Loc.T("StressGpuMax"), $"{Fmt(_maxGpuTemp, "°C")} · {Fmt(_maxGpuPower, Loc.T("UnitW"))}", null));
        if (gpuStart != null && gpuEnd != null && _mode is Mode.Gpu or Mode.System)
            rows.Add((Loc.T("StressGpuClocks"), $"{gpuStart.Value.ToString("N0", c)} → {gpuEnd.Value.ToString("N0", c)} {Loc.T("UnitMHz")}", null));
        if (_cpu != null) rows.Add((Loc.T("StressCpuChecks"), string.Format(Loc.T("StressErrorsFmt"), cpuErr), cpuErr > 0 ? Palette.BadColor : Palette.GoodColor));
        if (_ram != null) rows.Add((Loc.T("StressRamChecks"), string.Format(Loc.T("StressRamFmt"), (_ram.AllocatedMb / 1024.0).ToString("0.0", c), _ram.Passes.ToString("0.0", c), ramErr.ToString("N0", c)), ramErr > 0 ? Palette.BadColor : Palette.GoodColor));
        if (_gpuName != null) rows.Add((_gpuName, string.Format(Loc.T("StressErrorsFmt"), gpuErr), gpuErr > 0 ? Palette.BadColor : Palette.GoodColor));
        Widgets.Rows(_result, rows);
        _resultCard.IsVisible = true;
        _status.Text = Loc.T(_stopReason == "done" ? "StressFinished" : "StressStopped");

        StressResults.Last = new StressSummary(_mode.ToString().ToLowerInvariant(), secs, level == 0, findings.Select(f => f.Text).ToList());
    }

    private static string Fmt(float? v, string unit) => v is float x ? $"{x:0} {unit}" : "—";
}
