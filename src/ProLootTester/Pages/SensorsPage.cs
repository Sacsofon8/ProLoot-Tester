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

/// <summary>Раздел «Датчики»: температуры, нагрузка, частоты, вентиляторы в реальном времени.</summary>
public sealed class SensorsPage : UserControl
{
    // ---------- Плитки сводки ----------

    private sealed class Tile
    {
        public required string TitleKey;
        public required Func<List<HardwareReading>, SensorReading?> Pick;
        public required Func<float, Health> Rate;
        public readonly TextBlock Value = new() { FontSize = 32, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono };
        public readonly TextBlock Source = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        public readonly Sparkline Chart = new();
        public Control Card = null!;
    }

    private sealed record RowRefs(TextBlock Value, TextBlock Min, TextBlock Max);

    private static readonly SensorType[] TypeOrder =
    [
        SensorType.Temperature, SensorType.Load, SensorType.Clock, SensorType.Power, SensorType.Fan,
        SensorType.Control, SensorType.Voltage, SensorType.Current, SensorType.Data, SensorType.SmallData,
        SensorType.Throughput, SensorType.Level, SensorType.Energy, SensorType.Frequency, SensorType.Flow,
        SensorType.Noise, SensorType.Factor, SensorType.TimeSpan,
    ];

    private readonly List<Tile> _tiles;
    private readonly StackPanel _banners = new() { Spacing = 12, Margin = new Thickness(0, 0, 0, 12) };
    private readonly StackPanel _left = new() { Spacing = 12 };
    private readonly StackPanel _right = new() { Spacing = 12 };
    private readonly TextBlock _status = new() { FontSize = 14, Margin = new Thickness(0, 4, 0, 12) };
    private readonly Dictionary<string, RowRefs> _rows = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private List<HardwareReading> _last = [];
    private string _structure = "";
    private bool _busy;
    private bool _started;
    private bool _showAll;
    private readonly Button _showAllButton;

    public SensorsPage()
    {
        _status.Foreground = Palette.Muted;
        _tiles =
        [
            new Tile { TitleKey = "TileCpuTemp", Pick = d => CpuTemp(d), Rate = v => Rate(v, 75, 90) },
            new Tile { TitleKey = "TileCpuLoad", Pick = d => Find(d, IsCpu, SensorType.Load, "CPU Total"), Rate = _ => Health.None },
            new Tile { TitleKey = "TileCpuPower", Pick = d => Find(d, IsCpu, SensorType.Power, "Package", "CPU Package"), Rate = _ => Health.None },
            new Tile { TitleKey = "TileGpuTemp", Pick = d => Find(d, IsGpu, SensorType.Temperature, "GPU Core", "GPU Hot Spot"), Rate = v => Rate(v, 80, 90) },
            new Tile { TitleKey = "TileGpuLoad", Pick = d => Find(d, IsGpu, SensorType.Load, "GPU Core", "D3D 3D"), Rate = _ => Health.None },
            new Tile { TitleKey = "TileDiskTemp", Pick = d => MaxOf(d, h => h.Type == HardwareType.Storage, SensorType.Temperature), Rate = v => Rate(v, 55, 65) },
        ];

        _showAllButton = Ui.MakeButton("ShowAllSensors", "\uE71C", "pill");
        _showAllButton.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(_showAllButton, Loc.T("ShowAllSensorsTip"));
        _showAllButton.Click += (_, _) =>
        {
            _showAll = !_showAll;
            Ui.SetClass(_showAllButton, "active", _showAll);
            _structure = "";
            Rebuild();
            ApplyValues();
        };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        DockPanel.SetDock(_showAllButton, Dock.Right);
        header.Children.Add(_showAllButton);
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge(Glyphs.Sensors, 44), Ui.PageTitle("NavSensors", "SensorsSubtitle") },
        });

        var tileGrid = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 12) };
        foreach (var t in _tiles) tileGrid.Children.Add(BuildTile(t));

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        Grid.SetColumn(_right, 2);
        columns.Children.Add(_left);
        columns.Children.Add(_right);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Children = { header, _banners, tileGrid, _unavailable, _status, columns },
            },
        };

        Loc.Bind(_status, "SensorsLoading");
        _timer.Tick += async (_, _) => await TickAsync();
        Loc.Changed += () => { BuildBanners(); Rebuild(); ApplyValues(); };

        AttachedToVisualTree += async (_, _) =>
        {
            BuildBanners();
            if (!_started)
            {
                _started = true;
                await SensorService.Instance.OpenAsync();
                _status.IsVisible = false;
                if (!SensorService.Instance.IsOpen)
                {
                    _status.Text = $"{Loc.T("SensorsError")}: {SensorService.Instance.OpenError}";
                    _status.IsVisible = true;
                    return;
                }
                await TickAsync();
            }
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    // ---------- Обновление ----------

    private async Task TickAsync()
    {
        if (_busy || !SensorService.Instance.IsOpen) return;
        _busy = true;
        try
        {
            _last = await Task.Run(SensorService.Instance.Read);
            var structure = _showAll + "|" + string.Join("|", _last.Select(h => h.Id + ":" + h.Sensors.Count(ShowSensor)));
            if (structure != _structure)
            {
                _structure = structure;
                Rebuild();
            }
            ApplyValues();
            foreach (var t in _tiles)
            {
                var r = t.Pick(_last);
                if (r?.Value is float v) t.Chart.Push(v);
            }
        }
        finally { _busy = false; }
    }

    private void ApplyValues()
    {
        foreach (var hw in _last)
            foreach (var s in hw.Sensors)
            {
                if (!_rows.TryGetValue(s.Id, out var refs)) continue;
                refs.Value.Text = Format(s.Type, s.Value);
                refs.Min.Text = Format(s.Type, s.Min);
                refs.Max.Text = Format(s.Type, s.Max);
                refs.Value.Foreground = s.Type == SensorType.Temperature && s.Value is float tv && !SensorNames.IsThreshold(s.Name)
                    ? HealthBrush(hw.Type == HardwareType.Storage ? Rate(tv, 55, 65) : Rate(tv, 80, 95), Palette.Text)
                    : Palette.Text;
            }

        // Плитки без данных не показываем — они собираются в одну строку «Недоступно: …»
        var missing = new List<string>();
        foreach (var t in _tiles)
        {
            var r = t.Pick(_last);
            t.Card.IsVisible = r?.Value is float || _last.Count == 0;
            if (_last.Count > 0 && r?.Value is not float) missing.Add(Loc.T(t.TitleKey));
            if (r?.Value is float v)
            {
                var health = t.Rate(v);
                t.Value.Text = Format(r.Type, v);
                t.Value.Foreground = HealthBrush(health, Palette.Text);
                if (health is Health.Warn or Health.Bad) t.Chart.SetColor(health == Health.Warn ? Palette.WarnColor : Palette.BadColor);
                else t.Chart.SetNeutral(); // норма — нейтрально, цвет только у отклонений
                t.Source.Text = SensorNames.Translate(r.Name);
            }
            else
            {
                t.Value.Text = "—";
                t.Value.Foreground = Palette.Dim;
                t.Source.Text = Loc.T(t.TitleKey == "TileCpuTemp" || t.TitleKey == "TileCpuPower"
                    ? (!OperatingSystem.IsWindows() ? "NoData" : SensorService.IsAdmin ? "NeedPawnIo" : "NeedAdmin")
                    : "NoData");
            }
        }
        _unavailable.Text = missing.Count > 0 ? Loc.T("SensorsUnavailable") + " " + string.Join(", ", missing.Select(m => m.ToLowerInvariant())) : "";
        _unavailable.IsVisible = missing.Count > 0;
    }

    private readonly TextBlock _unavailable = new() { FontSize = 13, Foreground = Palette.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), IsVisible = false };

    /// <summary>
    /// В компактном виде скрываем служебные строки: десятки нулевых движков D3D,
    /// общую память Windows и «Fullscreen FPS» без активной игры.
    /// </summary>
    private bool ShowSensor(SensorReading s)
    {
        if (_showAll) return true;
        if (s.Value == null) return false;
        if (s.Name.StartsWith("D3D ", StringComparison.OrdinalIgnoreCase) &&
            !s.Name.Equals("D3D 3D", StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Name.Contains("Shared Memory", StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Name.Equals("Fullscreen FPS", StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Type == SensorType.Factor && s.Value < 0) return false;
        return true;
    }

    // ---------- Построение карточек ----------

    private void Rebuild()
    {
        _rows.Clear();
        _left.Children.Clear();
        _right.Children.Clear();

        int leftRows = 0, rightRows = 0;
        foreach (var hw in _last.OrderBy(h => HardwareOrder(h.Type)))
        {
            if (!hw.Sensors.Any(ShowSensor)) continue;
            var card = BuildCard(hw, out var weight);
            if (leftRows <= rightRows) { _left.Children.Add(card); leftRows += weight; }
            else { _right.Children.Add(card); rightRows += weight; }
        }
    }

    private Control BuildCard(HardwareReading hw, out int weight)
    {
        var body = new StackPanel { Spacing = 4 };
        var title = new TextBlock
        {
            Text = hw.Name,
            FontSize = 16,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 6),
            Children = { Ui.IconBadge(HardwareGlyph(hw.Type), 32), title },
        });

        body.Children.Add(Row(
            Cell("", Palette.Dim, 12), Cell(Loc.T("ColNow"), Palette.Dim, 12, true),
            Cell(Loc.T("ColMin"), Palette.Dim, 12, true), Cell(Loc.T("ColMax"), Palette.Dim, 12, true)));

        weight = 3;
        foreach (var group in hw.Sensors.Where(ShowSensor).GroupBy(s => s.Type).OrderBy(g => Array.IndexOf(TypeOrder, g.Key)))
        {
            body.Children.Add(new TextBlock
            {
                Text = TypeName(group.Key),
                FontSize = 13,
                FontWeight = FontWeight.Medium,
                Foreground = Palette.Purple,
                Margin = new Thickness(0, 8, 0, 2),
            });
            weight += 2;

            foreach (var s in group)
            {
                var v = Cell("—", Palette.Text, 13, true);
                var mn = Cell("—", Palette.Muted, 13, true);
                var mx = Cell("—", Palette.Muted, 13, true);
                _rows[s.Id] = new RowRefs(v, mn, mx);
                var nameCell = Cell(SensorNames.Translate(s.Name), Palette.Muted, 13);
                ToolTip.SetTip(nameCell, s.Name);
                body.Children.Add(Row(nameCell, v, mn, mx));
                weight++;
            }
        }
        return Ui.Card(body);
    }

    private static Grid Row(TextBlock name, TextBlock value, TextBlock min, TextBlock max)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,100,90,90") };
        Grid.SetColumn(value, 1);
        Grid.SetColumn(min, 2);
        Grid.SetColumn(max, 3);
        g.Children.Add(name);
        g.Children.Add(value);
        g.Children.Add(min);
        g.Children.Add(max);
        return g;
    }

    private static TextBlock Cell(string text, IBrush brush, double size, bool right = false) => new()
    {
        Text = text,
        Foreground = brush,
        FontSize = size,
        TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(0, 0, right ? 0 : 8, 0),
    };

    private Control BuildTile(Tile t)
    {
        t.Source.Foreground = Palette.Dim;
        t.Value.Text = "—";
        var title = Ui.Text(t.TitleKey, 13, Palette.Muted);
        var card = Ui.Card(new StackPanel
        {
            Spacing = 4,
            Children = { title, t.Value, t.Source, new Border { Height = 6 }, t.Chart },
        });
        card.Margin = new Thickness(6, 0, 6, 12);
        card.Padding = new Thickness(16);
        t.Card = card;
        return card;
    }

    // ---------- Предупреждения: администратор, PawnIO ----------

    private void BuildBanners()
    {
        _banners.Children.Clear();
        if (!OperatingSystem.IsWindows()) return;

        if (!SensorService.IsAdmin)
        {
            var b = Ui.MakeButton("RestartAdmin", "", "ghost");
            b.Click += (_, _) =>
            {
                if (SensorService.RestartAsAdmin())
                    (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            };
            _banners.Children.Add(Banner(Palette.WarnColor, "BannerAdminTitle", "BannerAdminText", b));
        }
        else if (!SensorService.IsPawnIoInstalled)
        {
            var b = Ui.MakeButton("OpenPawnIo", "", "ghost");
            b.Click += (_, _) => SensorService.OpenUrl("https://pawnio.eu/");
            _banners.Children.Add(Banner(Palette.WarnColor, "BannerPawnTitle", "BannerPawnText", b));
        }
    }

    private static Control Banner(Color color, string titleKey, string textKey, Button action)
    {
        var title = Ui.Text(titleKey, 15, new SolidColorBrush(color), FontWeight.Medium);
        var text = Ui.Text(textKey, 13, Palette.Muted);
        action.VerticalAlignment = VerticalAlignment.Center;
        var info = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 16, 0), Children = { title, text } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(action, 1);
        grid.Children.Add(info);
        grid.Children.Add(action);
        var card = Ui.Card(grid);
        card.BorderBrush = new SolidColorBrush(color, 0.6);
        card.Background = new SolidColorBrush(color, 0.07);
        return card;
    }

    // ---------- Выбор датчиков для плиток ----------

    private static bool IsCpu(HardwareReading h) => h.Type == HardwareType.Cpu;

    private static bool IsGpu(HardwareReading h) =>
        h.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuApple;

    /// <summary>Дискретная видеокарта важнее встроенной: NVIDIA, затем AMD, затем Intel.</summary>
    private static int GpuRank(HardwareType t) => t switch
    {
        HardwareType.GpuNvidia => 0,
        HardwareType.GpuAmd => 1,
        _ => 2,
    };

    private static SensorReading? Find(List<HardwareReading> data, Func<HardwareReading, bool> hw, SensorType type, params string[] names)
    {
        var candidates = data.Where(hw).OrderBy(h => GpuRank(h.Type)).ToList();
        foreach (var h in candidates)
        {
            foreach (var n in names)
            {
                var s = h.Sensors.FirstOrDefault(x => x.Type == type && x.Value != null &&
                                                      x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
                if (s != null) return s;
            }
            var any = h.Sensors.FirstOrDefault(x => x.Type == type && x.Value != null && !SensorNames.IsThreshold(x.Name));
            if (any != null) return any;
        }
        return null;
    }

    private static SensorReading? CpuTemp(List<HardwareReading> data) =>
        Find(data, IsCpu, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tctl)", "Package", "Core Max", "Core Average");

    private static SensorReading? MaxOf(List<HardwareReading> data, Func<HardwareReading, bool> hw, SensorType type) =>
        data.Where(hw).SelectMany(h => h.Sensors)
            .Where(s => s.Type == type && s.Value != null && !SensorNames.IsThreshold(s.Name))
            .MaxBy(s => s.Value);

    // ---------- Форматирование ----------

    private static Health Rate(float v, float warn, float bad) =>
        v >= bad ? Health.Bad : v >= warn ? Health.Warn : Health.Good;

    private static IBrush HealthBrush(Health h, IBrush fallback) => h switch
    {
        Health.Warn => new SolidColorBrush(Palette.WarnColor),
        Health.Bad => new SolidColorBrush(Palette.BadColor),
        _ => fallback,
    };

    internal static string Format(SensorType type, float? value)
    {
        if (value is not float v || float.IsNaN(v)) return "—";
        var c = CultureInfo.CurrentCulture;
        return type switch
        {
            SensorType.Temperature => v.ToString("0.0", c) + " °C",
            SensorType.Load or SensorType.Control or SensorType.Level => v.ToString("0.0", c) + " %",
            SensorType.Clock => v.ToString("0", c) + " " + Loc.T("UnitMHz"),
            SensorType.Fan => v.ToString("0", c) + " " + Loc.T("UnitRpm"),
            SensorType.Power => v.ToString("0.0", c) + " " + Loc.T("UnitW"),
            SensorType.Voltage => v.ToString("0.000", c) + " " + Loc.T("UnitV"),
            SensorType.Current => v.ToString("0.00", c) + " " + Loc.T("UnitA"),
            SensorType.Data => v.ToString("0.0", c) + " " + Loc.T("UnitGB"),
            SensorType.SmallData => v.ToString("0", c) + " " + Loc.T("UnitMB"),
            SensorType.Throughput => v >= 1024 * 1024
                ? (v / 1024 / 1024).ToString("0.0", c) + " " + Loc.T("UnitMBs")
                : (v / 1024).ToString("0", c) + " " + Loc.T("UnitKBs"),
            SensorType.Energy => v.ToString("0", c) + " " + Loc.T("UnitMWh"),
            SensorType.Frequency => v.ToString("0", c) + " " + Loc.T("UnitHz"),
            SensorType.Noise => v.ToString("0", c) + " dBA",
            SensorType.Flow => v.ToString("0.0", c) + " L/h",
            SensorType.TimeSpan => TimeSpan.FromSeconds(v).ToString(@"d\.hh\:mm\:ss", c),
            _ => v.ToString("0.00", c),
        };
    }

    private static string TypeName(SensorType t)
    {
        var key = "St" + t;
        var text = Loc.T(key);
        return text == key ? t.ToString() : text;
    }

    private static int HardwareOrder(HardwareType t) => t switch
    {
        HardwareType.Cpu => 0,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuApple => 1,
        HardwareType.Memory => 2,
        HardwareType.Motherboard or HardwareType.SuperIO => 3,
        HardwareType.Storage => 4,
        HardwareType.Battery => 5,
        _ => 6,
    };

    private static string HardwareGlyph(HardwareType t) => t switch
    {
        HardwareType.Cpu => Glyphs.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuApple => Glyphs.Gpu,
        HardwareType.Memory => Glyphs.Ram,
        HardwareType.Storage => Glyphs.Storage,
        HardwareType.Battery => Glyphs.Battery,
        HardwareType.Motherboard or HardwareType.SuperIO => Glyphs.Computer,
        _ => Glyphs.Sensors,
    };
}
