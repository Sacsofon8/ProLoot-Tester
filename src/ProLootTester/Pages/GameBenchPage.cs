using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Bench3D;
using ProLootTester.Localization;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>
/// Раздел «Игровой тест»: 3D-сцена с пролётом камеры, выбор API (DX11 / DX12 / Vulkan / Metal) и пресета.
/// Тест идёт отдельным процессом на весь экран; здесь — запуск, датчики видеокарты и результаты.
/// </summary>
public sealed class GameBenchPage : UserControl
{
    private readonly WrapPanel _apis = new();
    private readonly ComboBox _preset = new() { MinWidth = 320, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _windowed = new();
    private readonly Button _start;
    private readonly TextBlock _status = new() { FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _result = new() { Spacing = 12, IsVisible = false };
    private readonly StackPanel _history = new() { Spacing = 4 };
    private GfxApi _api = BenchOptions.Available()[0] == GfxApi.D3D11 && OperatingSystem.IsWindows() ? GfxApi.D3D12 : BenchOptions.Available()[0];
    private bool _running;

    public GameBenchPage()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 24),
            Children = { Ui.IconBadge("", 44), Ui.PageTitle("NavGame3D", "Game3DSubtitle") },
        };

        foreach (var api in BenchOptions.Available())
        {
            var b = new Button { Content = BenchOptions.ApiName(api), Margin = new Thickness(0, 0, 8, 8) };
            b.Classes.Add("pill");
            Ui.SetClass(b, "active", api == _api);
            var captured = api;
            b.Click += (_, _) =>
            {
                _api = captured;
                foreach (var x in _apis.Children.OfType<Button>()) Ui.SetClass(x, "active", ReferenceEquals(x, b));
            };
            _apis.Children.Add(b);
        }

        _preset.SelectedIndex = 1;
        _start = Ui.MakeButton("Game3DStart", "", "accent");
        _start.Click += async (_, _) => await RunAsync();

        Control Row(string key, Control c)
        {
            var l = Ui.Text(key, 13, Palette.Muted);
            l.Width = 150;
            l.VerticalAlignment = VerticalAlignment.Center;
            return new DockPanel { Children = { l, c } };
        }

        var windowedRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { _windowed, Ui.Text("Game3DWindowed", 13).Also(t => t.VerticalAlignment = VerticalAlignment.Center) },
        };

        var settings = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Ui.Text("Game3DDesc", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
                Row("Game3DApi", _apis),
                Row("Game3DPreset", _preset),
                Row("", windowedRow),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _start, _status } },
            },
        };

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Spacing = 12,
                Children =
                {
                    header,
                    Ui.Card(SplitWithPreview(settings)),
                    Ui.Card(_result).Also(c => c[!IsVisibleProperty] = _result[!IsVisibleProperty]),
                    Ui.Card(new StackPanel { Spacing = 8, Children = { Widgets.CardTitle("Game3DHistory", Glyphs.Report), _history } }),
                },
            },
        };
        Loc.Changed += UpdateTexts;
        UpdateTexts();
    }

    /// <summary>Настройки слева, справа — настоящий кадр из сцены теста.</summary>
    private static Control SplitWithPreview(Control settings)
    {
        var image = new Avalonia.Controls.Image
        {
            Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://ProLootTester/Assets/scene-preview.jpg"))),
            Stretch = Stretch.Uniform,
        };
        var frame = new Border
        {
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Width = 336,
            VerticalAlignment = VerticalAlignment.Top,
            Child = image,
        };
        var caption = Ui.Text("Game3DPreviewCaption", 12, Palette.Dim);
        caption.Margin = new Thickness(0, 8, 0, 0);
        var right = new StackPanel { Children = { frame, caption }, Margin = new Thickness(24, 0, 0, 0) };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(right, 1);
        grid.Children.Add(settings);
        grid.Children.Add(right);
        return grid;
    }

    private void UpdateTexts()
    {
        var idx = _preset.SelectedIndex;
        _preset.ItemsSource = BenchPreset.All.Select(p =>
            $"{Loc.T("Preset_" + p.Id)} · {p.Width} × {p.Height} · {string.Format(Loc.T("Game3DVramNeed"), (p.VramEstimate() / (1024.0 * 1024 * 1024)).ToString("0.0"))}").ToList();
        _preset.SelectedIndex = idx < 0 ? 1 : idx;
        if (_history.Children.Count == 0) _history.Children.Add(Ui.Text("Game3DNoRuns", 13, Palette.Muted));
    }

    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        _start.IsEnabled = false;
        var preset = BenchPreset.All[Math.Max(0, _preset.SelectedIndex)];
        var output = Path.Combine(Path.GetTempPath(), $"proloot-bench3d-{Guid.NewGuid():N}.json");
        var args = $"--bench3d --api {BenchOptions.ApiArg(_api)} --preset {preset.Id} --lang {Loc.Lang} --out \"{output}\"" + (_windowed.IsChecked == true ? " --windowed --size 1600x900" : "");
        _status.Text = Loc.T("Game3DRunning");
        _status.Foreground = Palette.Muted;

        // Датчики видеокарты во время прогона
        // и передача их тесту для панели показателей поверх кадра
        float? maxTemp = null, maxPower = null, maxClock = null, maxHot = null, maxMem = null, maxVram = null;
        Process? proc = null;
        bool reading = false;
        var sensorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        sensorTimer.Tick += async (_, _) =>
        {
            if (reading) return;
            reading = true;
            try
            {
                var data = await Task.Run(() => SensorService.Instance.Read());
                var s = LiveSnapshot.From(data);
                static float? Max(float? a, float? b) => b is float v ? Math.Max(a ?? v, v) : a;
                maxTemp = Max(maxTemp, s.GpuTemp);
                maxPower = Max(maxPower, s.GpuPower);
                maxClock = Max(maxClock, s.GpuClock);
                maxHot = Max(maxHot, s.GpuHotSpot);
                maxMem = Max(maxMem, s.GpuMemTemp);
                maxVram = Max(maxVram, s.GpuMemUsedMb);
                var line = new OverlaySensors
                {
                    Load = s.GpuLoad, VramUsedMb = s.GpuMemUsedMb, VramTotalMb = s.GpuMemTotalMb, Temp = s.GpuTemp, HotSpot = s.GpuHotSpot,
                    MemTemp = s.GpuMemTemp, Power = s.GpuPower, Clock = s.GpuClock, MemClock = s.GpuMemClock, Fan = s.GpuFanRpm,
                }.ToJson();
                if (proc is { HasExited: false })
                {
                    await proc.StandardInput.WriteLineAsync(line);
                    await proc.StandardInput.FlushAsync();
                }
            }
            catch { /* датчики необязательны */ }
            finally { reading = false; }
        };

        JsonObject? result = null;
        try
        {
            _ = SensorService.Instance.OpenAsync();
            sensorTimer.Start();
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("ProcessPath");
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardInput = true })!;
            proc = p;
            await p.WaitForExitAsync();
            proc = null;
            if (File.Exists(output)) result = JsonNode.Parse(await File.ReadAllTextAsync(output)) as JsonObject;
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            _status.Foreground = new SolidColorBrush(Palette.BadColor);
        }
        finally
        {
            sensorTimer.Stop();
            try { File.Delete(output); } catch { /* ignore */ }
            _running = false;
            _start.IsEnabled = true;
        }

        if (result == null) return;
        if (result["ok"]?.GetValue<bool>() != true)
        {
            var aborted = result["aborted"]?.GetValue<bool>() == true;
            _status.Text = aborted ? Loc.T("Game3DAborted") : string.Format(Loc.T("Game3DErrorFmt"), result["error"]?.ToString());
            _status.Foreground = new SolidColorBrush(aborted ? Palette.WarnColor : Palette.BadColor);
            return;
        }
        if (maxTemp != null) result["gpu_temp_max"] = Math.Round(maxTemp.Value, 1);
        if (maxPower != null) result["gpu_power_max"] = Math.Round(maxPower.Value, 1);
        if (maxClock != null) result["gpu_clock_max"] = Math.Round(maxClock.Value);
        if (maxHot != null) result["gpu_hotspot_max"] = Math.Round(maxHot.Value, 1);
        if (maxMem != null) result["gpu_mem_temp_max"] = Math.Round(maxMem.Value, 1);
        if (maxVram != null) result["vram_used_max_mb"] = Math.Round(maxVram.Value);
        Game3DResults.Last = result;
        _status.Text = "";
        ShowResult(result);
    }

    private static string N(JsonObject r, string key, string fmt = "0.0") =>
        r[key] is JsonNode n && double.TryParse(n.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v.ToString(fmt, System.Globalization.CultureInfo.CurrentCulture) : "—";

    private void ShowResult(JsonObject r)
    {
        _result.Children.Clear();
        _result.IsVisible = true;
        var score = new TextBlock { Text = N(r, "score", "0"), FontSize = 44, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono, Foreground = Palette.Accent };
        var head = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                Ui.Text("Game3DScore", 13, Palette.Muted),
                score,
                new TextBlock
                {
                    Text = $"{r["adapter"]} · {r["api_name"]} · {Loc.T("Preset_" + r["preset"])} · {r["width"]} × {r["height"]}",
                    FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap,
                },
            },
        };

        Control Stat(string key, string value) => new StackPanel
        {
            Spacing = 2,
            MinWidth = 140,
            Margin = new Thickness(0, 0, 20, 12),
            Children = { Ui.Text(key, 12, Palette.Muted), new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono } },
        };
        var stats = new WrapPanel
        {
            Children =
            {
                Stat("Game3DFpsAvg", N(r, "fps_avg")),
                Stat("Game3DFpsMin", N(r, "fps_min")),
                Stat("Game3DFpsMax", N(r, "fps_max")),
                Stat("Game3D1Low", N(r, "fps_1low")),
                Stat("Game3D01Low", N(r, "fps_01low")),
                Stat("Game3DStutters", N(r, "stutters", "0")),
            },
        };

        var graph = new Sparkline(200) { Height = 90 };
        graph.SetColor(Palette.AccentColor);
        foreach (var v in r["fps_graph"]?.AsArray() ?? []) if (v != null) graph.Push(v.GetValue<double>());

        var sensors = new List<string>();
        if (r["gpu_temp_max"] != null) sensors.Add(string.Format(Loc.T("Game3DTempFmt"), N(r, "gpu_temp_max", "0")));
        if (r["gpu_power_max"] != null) sensors.Add(string.Format(Loc.T("Game3DPowerFmt"), N(r, "gpu_power_max", "0")));
        if (r["gpu_clock_max"] != null) sensors.Add(string.Format(Loc.T("Game3DClockFmt"), N(r, "gpu_clock_max", "0")));
        if (r["gpu_hotspot_max"] != null) sensors.Add(string.Format(Loc.T("Game3DHotFmt"), N(r, "gpu_hotspot_max", "0")));
        if (r["gpu_mem_temp_max"] != null) sensors.Add(string.Format(Loc.T("Game3DMemTempFmt"), N(r, "gpu_mem_temp_max", "0")));
        if (r["vram_used_max_mb"] is JsonNode vr && double.TryParse(vr.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var vmb))
            sensors.Add(string.Format(Loc.T("Game3DVramFmt"), (vmb / 1024).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)));

        _result.Children.Add(Widgets.CardTitle("Game3DResult", ""));
        _result.Children.Add(head);
        _result.Children.Add(stats);
        _result.Children.Add(Ui.Text("Game3DGraph", 12, Palette.Muted));
        _result.Children.Add(graph);
        if (sensors.Count > 0) _result.Children.Add(new TextBlock { Text = string.Join(" · ", sensors), FontSize = 13, Foreground = Palette.Muted });

        if (_history.Children.Count == 1 && _history.Children[0] is TextBlock) _history.Children.Clear();
        _history.Children.Insert(0, new TextBlock
        {
            Text = $"{DateTime.Now:HH:mm}  {r["api_name"]} · {Loc.T("Preset_" + r["preset"])} — {N(r, "score", "0")} ({N(r, "fps_avg")} FPS, 1% {N(r, "fps_1low")})",
            FontSize = 13,
        });
    }
}

/// <summary>Последний результат игрового теста — для отчёта и отправки на сайт.</summary>
public static class Game3DResults
{
    public static JsonObject? Last { get; set; }
}
