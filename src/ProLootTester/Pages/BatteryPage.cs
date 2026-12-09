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

/// <summary>Раздел «Батарея»: износ и ёмкость, тест автономности под выбранной нагрузкой.</summary>
public sealed class BatteryPage : UserControl
{
    private sealed record Profile(string Key, string DescKey, Func<int, int> Threads, double CpuDuty, double GpuDuty);

    private static readonly Profile[] Profiles =
    [
        new("BatIdle", "BatIdleDesc", _ => 0, 0, 0),
        new("BatOffice", "BatOfficeDesc", n => Math.Min(2, n), 0.15, 0),
        new("BatMedium", "BatMediumDesc", n => Math.Max(2, n / 4), 0.35, 0.2),
        new("BatMax", "BatMaxDesc", n => Math.Max(1, n - 1), 1.0, 1.0),
    ];

    /// <summary>Режимы: быстрая оценка (минуты) или разряд до процента.</summary>
    private static readonly (string Key, int Minutes, int TargetPct)[] RunModes =
    [
        ("BatQuick5", 5, 0),
        ("BatQuick15", 15, 0),
        ("BatDown20", 0, 20),
        ("BatDown10", 0, 10),
    ];

    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(30);

    private readonly TextBlock _health = Widgets.Big(), _capacity = Widgets.Big(), _cycles = Widgets.Big(), _charge = Widgets.Big();
    private readonly TextBlock _healthSub = Widgets.Small(), _capacitySub = Widgets.Small(), _cyclesSub = Widgets.Small(), _chargeSub = Widgets.Small();
    private readonly Grid _info = new();
    private readonly StackPanel _main = new();
    private readonly Border _noBattery;

    private readonly List<RadioButton> _profileButtons = [];
    private readonly ComboBox _runMode = new() { MinWidth = 220 };
    private readonly Button _start;
    private readonly Button _report;
    private readonly TextBlock _status = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Grid _live = new();
    private readonly Sparkline _power = new(300);
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 6, IsVisible = false };

    private readonly Border _resultCard;
    private readonly TextBlock _resultBig = new() { FontSize = 28, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono, Foreground = Palette.Accent, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _resultLead = new() { FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Grid _result = new();

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private BatteryState? _state;
    private BatteryRunResult? _last;
    private bool _busy;

    // Текущий прогон
    private CancellationTokenSource? _cts;
    private Profile? _profile;
    private (string Key, int Minutes, int TargetPct) _mode;
    private readonly Stopwatch _clock = new();
    private CpuStress? _cpu;
    private Task? _gpuTask;
    private DateTimeOffset _startedAt;
    private double? _basePct, _baseMWh;
    private TimeSpan _baseAt;
    private double _nowPct;
    private double? _nowMWh;
    private readonly List<double> _rates = [];
    private string? _stopReason;

    public BatteryPage()
    {
        _status.Foreground = Palette.Muted;
        _progress.Foreground = Palette.Accent;

        var refresh = Ui.MakeButton("Refresh", Glyphs.Refresh, "ghost");
        refresh.VerticalAlignment = VerticalAlignment.Center;
        refresh.Click += async (_, _) => await RefreshAsync();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        DockPanel.SetDock(refresh, Dock.Right);
        header.Children.Add(refresh);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge(Glyphs.Battery, 44), Ui.PageTitle("NavBattery", "BatSubtitle") },
        });

        _noBattery = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { Ui.Text("NoBattery", 16, weight: FontWeight.Medium), Ui.Text("BatNoBatteryHint", 13, Palette.Muted) },
        });
        _noBattery.IsVisible = false;

        // Состояние
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 0, -6, 0) };
        tiles.Children.Add(Widgets.Tile("BatHealth", _health, _healthSub));
        tiles.Children.Add(Widgets.Tile("BatCapacityNow", _capacity, _capacitySub));
        tiles.Children.Add(Widgets.Tile("Cycles", _cycles, _cyclesSub));
        tiles.Children.Add(Widgets.Tile("Charge", _charge, _chargeSub));

        _report = Ui.MakeButton(OperatingSystem.IsMacOS() ? "BatMacSettings" : "BatWindowsReport", "", "ghost");
        _report.IsVisible = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        _report.Click += async (_, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                // Настройки батареи macOS: состояние, максимальная ёмкость, история заряда
                SensorService.OpenUrl("x-apple.systempreferences:com.apple.Battery-Settings.extension");
                return;
            }
            _report.IsEnabled = false;
            var path = await BatteryService.OpenWindowsReportAsync();
            _report.IsEnabled = true;
            if (path == null) _status.Text = Loc.T("BatReportFailed");
        };
        var infoCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { Widgets.CardTitle("BatState", Glyphs.Battery), _info, _report },
        });

        // Тест автономности
        var profiles = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 0, -6, 0) };
        foreach (var p in Profiles)
        {
            var rb = new RadioButton
            {
                GroupName = "bat-profile",
                IsChecked = p.Key == "BatOffice",
                Tag = p,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel { Spacing = 4, Children = { Ui.Text(p.Key, 14, weight: FontWeight.Medium), Ui.Text(p.DescKey, 12, Palette.Muted) } },
            };
            _profileButtons.Add(rb);
            var card = Ui.Card(rb);
            card.Margin = new Thickness(6, 0, 6, 8);
            card.Padding = new Thickness(12, 12);
            card.Background = Palette.IconBg;
            profiles.Children.Add(card);
        }
        FillModes();

        _start = Ui.MakeButton("BatStart", "", "accent");
        _start.Click += async (_, _) => await ToggleAsync();
        var modeLabel = Ui.Text("BatMode", 13, Palette.Muted);
        modeLabel.VerticalAlignment = VerticalAlignment.Center;
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 6, 0, 0),
            Children = { modeLabel, _runMode, _start },
        };
        _power.Height = 60;

        var testCard = Ui.Card(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("BatTest", ""),
                Ui.Text("BatTestDesc", 13, Palette.Muted),
                profiles,
                controls,
                _progress,
                _status,
                _live,
                _power,
            },
        });
        testCard.Margin = new Thickness(0, 12, 0, 0);

        _resultCard = Ui.Card(new StackPanel
        {
            Spacing = 8,
            Children = { Widgets.CardTitle("BatResult", ""), _resultBig, _resultLead, _result },
        });
        _resultCard.Margin = new Thickness(0, 12, 0, 0);
        _resultCard.IsVisible = false;

        var note = Ui.Text("BatNote", 12, Palette.Dim);
        note.Margin = new Thickness(2, 12, 0, 0);

        _main.Children.Add(tiles);
        _main.Children.Add(infoCard);
        _main.Children.Add(testCard);
        _main.Children.Add(_resultCard);
        _main.Children.Add(note);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, _noBattery, _main },
            },
        };

        _last = BatteryService.Load();
        _timer.Tick += async (_, _) => await TickAsync();
        Loc.Changed += () => { FillModes(); RenderState(); RenderLive(); RenderResult(); };
        AttachedToVisualTree += async (_, _) =>
        {
            await RefreshAsync();
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) => { if (_cts == null) _timer.Stop(); };
        RenderResult();
    }

    private void FillModes()
    {
        var index = _runMode.SelectedIndex;
        _runMode.Items.Clear();
        foreach (var m in RunModes) _runMode.Items.Add(new ComboBoxItem { Content = Loc.T(m.Key) });
        _runMode.SelectedIndex = index < 0 ? 0 : index;
    }

    private async Task RefreshAsync()
    {
        _state = await Task.Run(BatteryService.Read);
        RenderState();
    }

    // ---------- Состояние батареи ----------

    private void RenderState()
    {
        var s = _state;
        var c = CultureInfo.CurrentCulture;
        if (s == null) return;
        _noBattery.IsVisible = !s.Present;
        _main.IsVisible = s.Present;
        if (!s.Present) return;

        if (s.HealthPct is double h)
        {
            _health.Text = $"{h:0} %";
            _health.Foreground = new SolidColorBrush(h >= 80 ? Palette.GoodColor : h >= 60 ? Palette.WarnColor : Palette.BadColor);
            _healthSub.Text = Loc.T(h >= 80 ? "BatHealthGood" : h >= 60 ? "BatHealthWorn" : "BatHealthBad");
        }
        else
        {
            _health.Text = "—";
            _healthSub.Text = Loc.T("BatHealthUnknown");
        }
        _capacity.Text = s.FullMWh is double f ? $"{f / 1000:0.0} {Loc.T("UnitWh")}" : "—";
        _capacitySub.Text = s.DesignMWh is double d ? string.Format(Loc.T("BatDesignFmt"), (d / 1000).ToString("0.0", c)) : "";
        _cycles.Text = s.Cycles is int cy ? cy.ToString(c) : "—";
        _cyclesSub.Text = Loc.T("BatCyclesSub");
        _charge.Text = s.ChargePct is double p ? $"{p:0} %" : "—";
        _chargeSub.Text = s.OnAc switch
        {
            true => Loc.T("BatOnAc") + (s.ChargeW > 0 ? $" · +{s.ChargeW:0.0} {Loc.T("UnitW")}" : ""),
            false => Loc.T("BatOnBattery") + (s.DischargeW > 0 ? $" · −{s.DischargeW:0.0} {Loc.T("UnitW")}" : ""),
            _ => "",
        };

        var rows = new List<(string, string, Color?)>();
        if (s.Name != null) rows.Add((Loc.T("Name"), s.Name, null));
        if (s.Manufacturer != null) rows.Add((Loc.T("Manufacturer"), s.Manufacturer, null));
        if (s.DesignMWh is double dm) rows.Add((Loc.T("DesignCapacity"), $"{dm.ToString("N0", c)} {Loc.T("UnitMWh")}", null));
        if (s.FullMWh is double fm) rows.Add((Loc.T("FullCapacity"), $"{fm.ToString("N0", c)} {Loc.T("UnitMWh")}", null));
        if (s.HealthPct is double hp)
            rows.Add((Loc.T("Wear"), $"{100 - hp:0} %", hp >= 80 ? Palette.GoodColor : hp >= 60 ? Palette.WarnColor : Palette.BadColor));
        if (s.RemainingMWh is double rm) rows.Add((Loc.T("BatRemaining"), $"{rm.ToString("N0", c)} {Loc.T("UnitMWh")}", null));
        if (s.VoltageV is double v) rows.Add((Loc.T("BatVoltage"), $"{v:0.00} {Loc.T("UnitV")}", null));
        if (s.WindowsEstimateMin is int est && s.OnAc == false) rows.Add((Loc.T(OperatingSystem.IsMacOS() ? "BatMacEstimate" : "BatWindowsEstimate"), Widgets.Minutes(est), null));
        Widgets.Rows(_info, rows);

        if (_cts == null)
        {
            _start.IsEnabled = true;
            if (s.OnAc == true) _status.Text = Loc.T("BatUnplug");
            else if (_status.Text == Loc.T("BatUnplug") || string.IsNullOrEmpty(_status.Text)) _status.Text = Loc.T("BatReady");
        }
    }

    // ---------- Тест автономности ----------

    private async Task ToggleAsync()
    {
        if (_cts != null)
        {
            _stopReason ??= "user";
            _cts.Cancel();
            return;
        }

        var (onAc, pct) = BatteryService.Quick();
        if (onAc == true)
        {
            _status.Text = Loc.T("BatUnplug");
            return;
        }

        _profile = _profileButtons.FirstOrDefault(b => b.IsChecked == true)?.Tag as Profile ?? Profiles[1];
        _mode = RunModes[Math.Clamp(_runMode.SelectedIndex, 0, RunModes.Length - 1)];
        if (_mode.TargetPct > 0 && pct is double p0 && p0 <= _mode.TargetPct + 5)
        {
            _status.Text = string.Format(Loc.T("BatTooLow"), _mode.TargetPct + 5);
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _stopReason = null;
        _basePct = _baseMWh = null;
        _nowMWh = null;
        _nowPct = pct ?? 0;
        _rates.Clear();
        _power.Clear();
        _cpu = null;
        _gpuTask = null;
        _startedAt = DateTimeOffset.Now;
        SetRunning(true);
        BatteryService.KeepAwake(true);

        try
        {
            await SensorService.Instance.OpenAsync();
            var n = Environment.ProcessorCount;
            var threads = _profile.Threads(n);
            if (threads > 0)
            {
                _cpu = new CpuStress();
                _cpu.Start(threads, _profile.CpuDuty, ct);
            }
            if (_profile.GpuDuty > 0)
                _gpuTask = Task.Run(() => GpuBenchmark.Stress(_profile.GpuDuty, (_, _, _) => { }, ct), ct);

            _clock.Restart();
            _progress.IsVisible = true;
            _progress.Value = 0;
            _timer.Start();
            await TickAsync();

            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(500);
                if (_mode.Minutes > 0 && _clock.Elapsed >= WarmUp + TimeSpan.FromMinutes(_mode.Minutes)) { _stopReason = "done"; break; }
                if (_mode.TargetPct > 0 && _basePct != null && _nowPct <= _mode.TargetPct) { _stopReason = "done"; break; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _stopReason = "error: " + ex.Message; }
        finally
        {
            _cts.Cancel();
            _clock.Stop();
            var cpu = _cpu;
            await Task.Run(() => cpu?.Join());
            if (_gpuTask != null)
            {
                try { await _gpuTask; }
                catch { /* без видеокарты тест батареи всё равно имеет смысл */ }
            }
            BatteryService.KeepAwake(false);
            _cts.Dispose();
            _cts = null;
            _progress.IsVisible = false;
            SetRunning(false);
            Finish();
            await RefreshAsync();
        }
    }

    private void SetRunning(bool running)
    {
        if (((StackPanel)_start.Content!).Children[1] is TextBlock label)
            label.Text = Loc.T(running ? "BatStop" : "BatStart");
        foreach (var b in _profileButtons) b.IsEnabled = !running;
        _runMode.IsEnabled = !running;
    }

    private async Task TickAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_cts == null)
            {
                // Без теста — просто обновляем состояние раз в 10 секунд
                if (DateTime.Now.Second % 10 < 2) await RefreshAsync();
                return;
            }

            var (onAc, pct) = BatteryService.Quick();
            var state = await Task.Run(BatteryService.Read);
            LiveSnapshot? snap = SensorService.Instance.IsOpen ? await Task.Run(() => LiveSnapshot.From(SensorService.Instance.Read())) : null;
            _state = state;

            if (onAc == true && _cts is { } cts)
            {
                _stopReason = "ac";
                cts.Cancel();
                return;
            }

            if (pct is double p) _nowPct = p;
            _nowMWh = state.RemainingMWh ?? snap?.BatteryRemainingMWh;
            var rate = state.DischargeW ?? snap?.BatteryRateW;

            // Замер начинается после прогрева: потребление успевает установиться
            if (_clock.Elapsed >= WarmUp)
            {
                if (_basePct == null)
                {
                    _basePct = _nowPct;
                    _baseMWh = _nowMWh;
                    _baseAt = _clock.Elapsed;
                }
                if (rate is double r && r > 0.1)
                {
                    _rates.Add(r);
                    _power.Push(r);
                }
            }

            if (_mode.Minutes > 0)
                _progress.Value = Math.Min(1, _clock.Elapsed.TotalSeconds / (WarmUp.TotalSeconds + _mode.Minutes * 60));
            else if (_basePct is double b && b > _mode.TargetPct)
                _progress.Value = Math.Clamp((b - _nowPct) / (b - _mode.TargetPct), 0, 1);

            RenderState();
            RenderLive();
        }
        catch { /* датчики не критичны */ }
        finally { _busy = false; }
    }

    /// <summary>Средняя мощность разряда: по израсходованной энергии (точнее) или по датчику.</summary>
    private (double? AvgW, double DrainedMWh, double MeasuredMin) Measure()
    {
        var measured = _basePct == null ? TimeSpan.Zero : _clock.Elapsed - _baseAt;
        var hours = measured.TotalHours;
        double drained = _baseMWh is double b0 && _nowMWh is double n0 ? Math.Max(0, b0 - n0) : 0;
        double? avg = null;
        if (drained >= 300 && measured.TotalMinutes >= 2) avg = drained / 1000 / hours;
        else if (_rates.Count >= 5) avg = _rates.Average();
        if (drained == 0 && avg is double a) drained = a * hours * 1000;
        return (avg, drained, measured.TotalMinutes);
    }

    private void RenderLive()
    {
        if (_cts == null) return;
        var c = CultureInfo.CurrentCulture;
        var (avg, drained, _) = Measure();
        _status.Text = _clock.Elapsed < WarmUp
            ? string.Format(Loc.T("BatWarmUp"), (int)(WarmUp - _clock.Elapsed).TotalSeconds)
            : Loc.T("BatMeasuring");

        var rows = new List<(string, string, Color?)>
        {
            (Loc.T("StressElapsed"), Widgets.Clock(_clock.Elapsed), null),
            (Loc.T("Charge"), _basePct is double bp ? $"{bp:0} % → {_nowPct:0} %" : $"{_nowPct:0} %", null),
        };
        if (_rates.Count > 0) rows.Add((Loc.T("BatPowerNow"), $"{_rates[^1]:0.0} {Loc.T("UnitW")}", null));
        if (avg is double a)
        {
            rows.Add((Loc.T("BatPowerAvg"), $"{a:0.0} {Loc.T("UnitW")}", null));
            rows.Add((Loc.T("BatDrained"), $"{(drained / 1000).ToString("0.00", c)} {Loc.T("UnitWh")}", null));
            if (_state?.FullMWh is double f) rows.Add((Loc.T("BatRuntimeFull"), "≈ " + Widgets.Minutes(f / 1000 / a * 60), Palette.AccentColor));
            if (_nowMWh is double n) rows.Add((Loc.T("BatRuntimeLeft"), "≈ " + Widgets.Minutes(n / 1000 / a * 60), null));
        }
        Widgets.Rows(_live, rows);
    }

    private void Finish()
    {
        var (avg, drained, measuredMin) = Measure();
        var completed = _stopReason == "done";
        if (avg == null || measuredMin < 1)
        {
            _status.Text = Loc.T(_stopReason == "ac" ? "BatStoppedAc" : "BatNotEnough");
            Widgets.Rows(_live, []);
            return;
        }

        var full = _state?.FullMWh;
        // Нет данных о полной ёмкости — оцениваем по снижению процента заряда
        if (full == null && _basePct is double bp && bp - _nowPct >= 3 && drained > 0)
            full = drained / (bp - _nowPct) * 100;

        _last = new BatteryRunResult(_startedAt, _profile!.Key, _mode.Key, measuredMin, _basePct ?? _nowPct, _nowPct,
            drained, avg.Value, full, _state?.DesignMWh, completed, _stopReason);
        BatteryService.Save(_last);
        _status.Text = Loc.T(completed ? "BatDone" : _stopReason == "ac" ? "BatStoppedAc" : "BatStoppedEarly");
        Widgets.Rows(_live, []);
        RenderResult();
    }

    private void RenderResult()
    {
        var r = _last;
        if (r == null) { _resultCard.IsVisible = false; return; }
        var c = CultureInfo.CurrentCulture;
        _resultCard.IsVisible = true;
        _resultBig.Text = r.RuntimeFullMin is double full
            ? "≈ " + Widgets.Minutes(full)
            : $"{r.AvgW:0.0} {Loc.T("UnitW")}";
        _resultLead.Text = string.Format(Loc.T("BatResultLead"), Loc.T(r.Profile)) +
                           (r.Completed ? "" : " " + Loc.T("BatResultPartial"));

        var rows = new List<(string, string, Color?)>
        {
            (Loc.T("BatProfile"), Loc.T(r.Profile), null),
            (Loc.T("BatMode"), Loc.T(r.Mode), null),
            (Loc.T("BatPowerAvg"), $"{r.AvgW:0.0} {Loc.T("UnitW")}", null),
            (Loc.T("BatMeasured"), $"{Widgets.Minutes(r.DurationMin)} · {r.StartPct:0} % → {r.EndPct:0} %", null),
            (Loc.T("BatDrained"), $"{(r.DrainedMWh / 1000).ToString("0.00", c)} {Loc.T("UnitWh")}", null),
        };
        if (r.RuntimeNewMin is double n && r.RuntimeFullMin is double f)
        {
            rows.Add((Loc.T("BatRuntimeNew"), "≈ " + Widgets.Minutes(n), null));
            rows.Add((Loc.T("BatRuntimeLost"), "≈ " + Widgets.Minutes(Math.Max(0, n - f)), n - f > 30 ? Palette.WarnColor : null));
        }
        if (r.FullMWh is double fm && r.DesignMWh is double dm && dm > 0)
            rows.Add((Loc.T("BatHealth"), $"{Math.Min(100, fm / dm * 100):0} %", fm / dm >= 0.8 ? Palette.GoodColor : fm / dm >= 0.6 ? Palette.WarnColor : Palette.BadColor));
        rows.Add((Loc.T("BatTestedAt"), r.StartedAt.LocalDateTime.ToString("g", c), null));
        Widgets.Rows(_result, rows);
    }
}
