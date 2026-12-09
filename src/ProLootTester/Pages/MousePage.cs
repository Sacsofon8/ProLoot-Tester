using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services.Input;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>
/// Раздел «Мышь и тачпад»: кнопки и дребезг, двойной клик, колесо, частота опроса, срыв сенсора,
/// дрожание и прямые линии, проверка DPI, жесты тачпада.
/// В Windows частота, скорость и DPI считаются по сырым пакетам мыши (Raw Input) — точно;
/// в macOS и Linux — по движению курсора (приблизительно, с учётом ускорения курсора).
/// </summary>
public sealed class MousePage : UserControl
{
    private static readonly IBrush PadBg = new SolidColorBrush(Color.Parse("#111112"));
    private static readonly IBrush TileBg = new SolidColorBrush(Color.Parse("#1F1F21"));
    private static readonly IBrush TileDone = new SolidColorBrush(Color.Parse("#1D3328"));
    private static readonly IBrush TileDown = new SolidColorBrush(Color.Parse("#F1DC39"));
    private static readonly IBrush DarkText = new SolidColorBrush(Color.Parse("#1A1806"));
    private static readonly IBrush Trail = new SolidColorBrush(Color.Parse("#A1A1A6"));
    private static readonly IBrush Good = new SolidColorBrush(Palette.GoodColor);
    private static readonly IBrush Warn = new SolidColorBrush(Palette.WarnColor);
    private static readonly IBrush Bad = new SolidColorBrush(Palette.BadColor);

    private const int ChatterMs = 60;   // повторное нажатие быстрее — дребезг контактов
    private static readonly string[] ButtonIds = ["left", "right", "middle", "back", "forward"];

    private readonly Dictionary<string, (Border Tile, TextBlock Count, TextBlock Info)> _tiles = [];
    private readonly Dictionary<string, ulong> _lastDown = [];
    private readonly Dictionary<string, ulong> _lastUp = [];
    private readonly TextBlock _chatter = Big();
    private readonly TextBlock _dbl = Big();
    private readonly TextBlock _dblInfo = Small();
    private readonly StackPanel _log = new() { Spacing = 2 };

    private readonly TextBlock _wheelUp = Big(), _wheelDown = Big(), _wheelH = Big(), _wheelRev = Big();
    private readonly StackPanel _wheelStrip = new() { Orientation = Orientation.Horizontal, Spacing = 2, Height = 34 };
    private readonly List<(ulong T, int Dir)> _wheelHist = [];

    private readonly MotionAnalyzer _motion = new(raw: RawMouse.Supported);
    private readonly TextBlock _rateNow = Big(), _ratePeak = Big(), _speedPeak = Big(), _spin = Big();
    private readonly TextBlock _rateNote = Small(), _speedNote = Small();
    private readonly Sparkline _speedGraph = new(240) { Height = 70 };
    private readonly NumericUpDown _dpiClaimed = new() { Minimum = 100, Maximum = 50000, Increment = 100, Value = 800, Width = 150, FormatString = "0" };

    private readonly Canvas _lines = new() { Background = PadBg, Height = 260, ClipToBounds = true };
    private readonly TextBlock _lineResult = Small();
    private Polyline? _stroke;
    private readonly List<Point> _strokePts = [];
    private readonly TextBlock _jitter = Small();
    private readonly Button _jitterBtn;
    private DateTime? _jitterUntil;
    private int _jitterCount;

    private readonly ComboBox _dpiDistance = new() { Width = 110 };
    private readonly Button _dpiBtn;
    private readonly TextBlock _dpiResult = Small();
    private bool _dpiRunning;
    private long _dpiSumX, _dpiSumY;

    private readonly Dictionary<string, TextBlock> _gestures = [];

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TopLevel? _top;

    public MousePage()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 24),
            Children = { Ui.IconBadge(Glyphs.Mouse, 44), Ui.PageTitle("NavMouse", "MouseSubtitle") },
        };

        var reset = Ui.MakeButton("ResetTest", Glyphs.Refresh, "ghost");
        reset.Click += (_, _) => ResetAll();
        reset.HorizontalAlignment = HorizontalAlignment.Right;

        _jitterBtn = Ui.MakeButton("MouseJitterStart", "", "ghost");
        _jitterBtn.Click += (_, _) => StartJitter();
        _dpiBtn = Ui.MakeButton("MouseDpiStart", "", "ghost");
        _dpiBtn.Click += (_, _) => ToggleDpi();

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Spacing = 12,
                Children =
                {
                    new DockPanel { Children = { reset, header } },
                    Ui.Card(ButtonsCard()),
                    Ui.Card(WheelCard()),
                    Ui.Card(MotionCard()),
                    Ui.Card(LinesCard()),
                    Ui.Card(DpiCard()),
                    Ui.Card(TouchpadCard()),
                },
            },
        };

        _timer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) =>
        {
            _top = TopLevel.GetTopLevel(this);
            if (RawMouse.Supported)
            {
                RawMouse.Received += OnRaw;
                RawMouse.Start();
            }
            else
            {
                if (OperatingSystem.IsMacOS()) DisableMacCoalescing();
                _top?.AddHandler(PointerMovedEvent, OnAnyMove, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
            }
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _timer.Stop();
            if (RawMouse.Supported) RawMouse.Received -= OnRaw;
            _top?.RemoveHandler(PointerMovedEvent, OnAnyMove);
        };
        Loc.Changed += UpdateTexts;
        UpdateTexts();
    }

    private static TextBlock Big() => new() { FontSize = 28, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono, Text = "—" };

    private static TextBlock Small() => new() { FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };

    private static Control Stat(string key, TextBlock value) => new StackPanel
    {
        Spacing = 2,
        MinWidth = 150,
        Children = { Ui.Text(key, 12, Palette.Muted), value },
    };

    private static Border Pad(string hintKey, double height)
    {
        var hint = Ui.Text(hintKey, 14, Palette.Dim);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.TextAlignment = TextAlignment.Center;
        hint.TextWrapping = TextWrapping.Wrap;
        hint.IsHitTestVisible = false;
        return new Border
        {
            Background = PadBg,
            CornerRadius = new CornerRadius(10),
            BorderBrush = Palette.Line,
            BorderThickness = new Thickness(1),
            Height = height,
            Child = hint,
            Cursor = new Cursor(StandardCursorType.Cross),
        };
    }

    // =====================================================================
    // Кнопки, дребезг, двойной клик
    // =====================================================================

    private Control ButtonsCard()
    {
        var tiles = new WrapPanel();
        foreach (var id in ButtonIds)
        {
            var count = new TextBlock { FontSize = 24, FontWeight = FontWeight.Medium, FontFamily = Palette.Mono, Text = "0", HorizontalAlignment = HorizontalAlignment.Center };
            var info = new TextBlock { FontSize = 11, Foreground = Palette.Muted, HorizontalAlignment = HorizontalAlignment.Center, Text = "" };
            var tile = new Border
            {
                Width = 150,
                Height = 86,
                Margin = new Thickness(0, 0, 12, 12),
                CornerRadius = new CornerRadius(10),
                Background = TileBg,
                BorderBrush = Palette.Line,
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 2,
                    Children = { Ui.Text("MouseBtn_" + id, 13, Palette.Muted).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center), count, info },
                },
            };
            _tiles[id] = (tile, count, info);
            tiles.Children.Add(tile);
        }

        var pad = Pad("MouseButtonsHint", 170);
        pad.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(pad);
            if (Id(p.Properties.PointerUpdateKind) is not { } id) return;
            e.Handled = true;
            OnButton(id, down: true, e.Timestamp, e.ClickCount);
        };
        pad.PointerReleased += (_, e) =>
        {
            var p = e.GetCurrentPoint(pad);
            if (Id(p.Properties.PointerUpdateKind) is not { } id) return;
            e.Handled = true;
            OnButton(id, down: false, e.Timestamp, 0);
        };
        // Контекстное меню и «назад» в навигации не нужны
        pad.ContextRequested += (_, e) => e.Handled = true;

        var stats = new WrapPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            Children = { Stat("MouseChatter", _chatter), Stat("MouseDoubleClicks", _dbl) },
        };

        return new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("MouseButtonsTitle", Glyphs.Mouse),
                Ui.Text("MouseButtonsDesc", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
                tiles,
                pad,
                stats,
                _dblInfo,
                new Border { MaxHeight = 120, Child = new ScrollViewer { Content = _log } },
                Ui.ResultBar("mouse"),
            },
        };
    }

    private static string? Id(PointerUpdateKind k) => k switch
    {
        PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => "left",
        PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => "right",
        PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => "middle",
        PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => "back",
        PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => "forward",
        _ => null,
    };

    private void OnButton(string id, bool down, ulong ts, int clickCount)
    {
        var (tile, count, info) = _tiles[id];
        if (!down)
        {
            _lastUp[id] = ts;
            tile.Background = TileDone;
            foreach (var t in ((StackPanel)tile.Child!).Children.OfType<TextBlock>()) t.Foreground = t == count ? Palette.Text : Palette.Muted;
            return;
        }

        tile.Background = TileDown;
        foreach (var t in ((StackPanel)tile.Child!).Children.OfType<TextBlock>()) t.Foreground = DarkText;
        InputResults.Clicks[id] = InputResults.Clicks.GetValueOrDefault(id) + 1;
        count.Text = InputResults.Clicks[id].ToString();

        if (_lastDown.TryGetValue(id, out var prev))
        {
            var interval = (long)(ts - prev);
            var gapAfterUp = _lastUp.TryGetValue(id, out var up) && up >= prev ? (long)(ts - up) : -1;
            info.Text = string.Format(Loc.T("MouseIntervalFmt"), interval);
            // Дребезг: второе нажатие через считаные миллисекунды — человек так быстро не жмёт
            if (interval < ChatterMs || gapAfterUp is >= 0 and < 12)
            {
                InputResults.Chatter++;
                Log(string.Format(Loc.T("MouseChatterLogFmt"), Loc.T("MouseBtn_" + id), interval), Bad);
            }
        }
        _lastDown[id] = ts;

        if (id == "left" && clickCount == 2)
        {
            InputResults.DoubleClicks++;
            var interval = _lastDownPrevLeft is ulong p2 ? (long)(ts - p2) : 0;
            _dblInfo.Text = string.Format(Loc.T("MouseDoubleInfoFmt"), interval, DoubleClickTimeMs());
        }
        if (id == "left") _lastDownPrevLeft = ts;
        InputResults.Notify();
        UpdateTexts();
    }

    private ulong? _lastDownPrevLeft;

    private void Log(string text, IBrush brush)
    {
        _log.Children.Insert(0, new TextBlock { Text = $"{DateTime.Now:HH:mm:ss}  {text}", FontSize = 12, Foreground = brush });
        while (_log.Children.Count > 40) _log.Children.RemoveAt(_log.Children.Count - 1);
    }

    /// <summary>Системная задержка двойного клика.</summary>
    private static int DoubleClickTimeMs()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return (int)GetDoubleClickTime();
            if (OperatingSystem.IsMacOS())
            {
                var v = Services.Platform.Mac.ObjC.MsgD(Services.Platform.Mac.ObjC.Class("NSEvent"), Services.Platform.Mac.ObjC.Sel("doubleClickInterval"));
                return (int)Math.Round(v * 1000);
            }
        }
        catch { /* ignore */ }
        return 400;
    }

    [System.Runtime.InteropServices.DllImport("user32")] private static extern uint GetDoubleClickTime();

    // =====================================================================
    // Колесо
    // =====================================================================

    private Control WheelCard()
    {
        var pad = Pad("MouseWheelHint", 140);
        pad.PointerWheelChanged += (_, e) =>
        {
            e.Handled = true;
            OnWheel(e.Delta, e.Timestamp, e.KeyModifiers);
        };
        return new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("MouseWheelTitle", ""),
                Ui.Text("MouseWheelDesc", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
                pad,
                _wheelStrip,
                new WrapPanel
                {
                    Children = { Stat("MouseWheelUp", _wheelUp), Stat("MouseWheelDown", _wheelDown), Stat("MouseWheelSide", _wheelH), Stat("MouseWheelRev", _wheelRev) },
                },
            },
        };
    }

    private void OnWheel(Vector delta, ulong ts, KeyModifiers mods)
    {
        // Ctrl + колесо от точного тачпада Windows — это щипок
        if (mods.HasFlag(KeyModifiers.Control)) MarkGesture("pinch");
        var fractional = Math.Abs(delta.Y - Math.Round(delta.Y)) > 0.01 || Math.Abs(delta.X - Math.Round(delta.X)) > 0.01;
        if (fractional) MarkGesture(Math.Abs(delta.X) > Math.Abs(delta.Y) ? "scrollH" : "scrollV");

        if (delta.X != 0)
        {
            if (delta.X > 0) InputResults.WheelLeft++; else InputResults.WheelRight++;
            if (fractional) MarkGesture("scrollH");
        }
        if (delta.Y == 0) { UpdateTexts(); return; }

        var dir = delta.Y > 0 ? 1 : -1;
        if (dir > 0) InputResults.WheelUp++; else InputResults.WheelDown++;

        // Обратный шаг: во время уверенной прокрутки в одну сторону вдруг шаг в другую (износ энкодера)
        _wheelHist.Add((ts, dir));
        _wheelHist.RemoveAll(w => ts - w.T > 400);
        if (!fractional && _wheelHist.Count >= 4)
        {
            var before = _wheelHist.Take(_wheelHist.Count - 1).TakeLast(3).ToList();
            if (before.All(w => w.Dir == -dir) && ts - before[^1].T < 120)
            {
                InputResults.WheelReversals++;
                Log(Loc.T("MouseWheelRevLog"), Warn);
            }
        }

        var bar = new Border
        {
            Width = 6,
            Height = 30,
            CornerRadius = new CornerRadius(2),
            Background = dir > 0 ? Good : Palette.Purple,
            VerticalAlignment = dir > 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom,
        };
        _wheelStrip.Children.Add(bar);
        while (_wheelStrip.Children.Count > 120) _wheelStrip.Children.RemoveAt(0);
        InputResults.Notify();
        UpdateTexts();
    }

    // =====================================================================
    // Частота опроса и срыв сенсора
    // =====================================================================

    private Control MotionCard()
    {
        var pad = Pad("MouseMotionHint", 200);
        if (!RawMouse.Supported)
        {
            pad.PointerMoved += (_, e) => FeedPointer(e, pad);
        }
        _speedGraph.SetColor(Color.FromArgb(160, 0xED, 0xED, 0xED));
        _dpiClaimed.ValueChanged += (_, _) => UpdateScale();
        UpdateScale();

        var dpiRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            IsVisible = RawMouse.Supported,
            Children = { Ui.Text("MouseDpiClaimed", 13, Palette.Muted).Also(t => t.VerticalAlignment = VerticalAlignment.Center), _dpiClaimed },
        };

        return new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("MouseMotionTitle", ""),
                Ui.Text(RawMouse.Supported ? "MouseMotionDesc" : "MouseMotionDescApprox", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
                dpiRow,
                pad,
                _speedGraph,
                new WrapPanel
                {
                    Children = { Stat("MouseRateNow", _rateNow), Stat("MouseRatePeak", _ratePeak), Stat("MouseSpeedPeak", _speedPeak), Stat("MouseSpinOuts", _spin) },
                },
                _rateNote,
                _speedNote,
            },
        };
    }

    private void UpdateScale() => _motion.Scale = RawMouse.Supported ? 1.0 / (double)(_dpiClaimed.Value ?? 800) : 1;

    private void OnRaw(RawMouse.Report r)
    {
        var t = r.Ticks / (double)Stopwatch.Frequency;
        if (r.Dx != 0 || r.Dy != 0)
        {
            _motion.Feed(t, r.Dx, r.Dy);
            if (_jitterUntil != null) Interlocked.Increment(ref _jitterCount);
            if (_dpiRunning)
            {
                Interlocked.Add(ref _dpiSumX, r.Dx);
                Interlocked.Add(ref _dpiSumY, r.Dy);
            }
        }
    }

    private Point? _lastPos;

    private double? _tsOffset;

    /// <summary>Время события в шкале Stopwatch (секунды): у событий Avalonia своя точка отсчёта.</summary>
    private double EventTime(ulong timestamp)
    {
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var ts = timestamp / 1000.0;
        if (_tsOffset is not double off || Math.Abs(ts + off - now) > 0.5) _tsOffset = off = now - ts;
        return ts + off;
    }

    private void FeedPointer(PointerEventArgs e, Visual relativeTo)
    {
        var t = EventTime(e.Timestamp);
        foreach (var p in e.GetIntermediatePoints(relativeTo))
        {
            if (_lastPos is Point last) _motion.Feed(t, p.Position.X - last.X, p.Position.Y - last.Y);
            _lastPos = p.Position;
        }
    }

    /// <summary>Движение в любом месте окна (macOS и Linux): для проверки дрожания.</summary>
    private void OnAnyMove(object? sender, PointerEventArgs e)
    {
        if (_jitterUntil != null && e.Pointer.Type == PointerType.Mouse) _jitterCount++;
    }

    private static void DisableMacCoalescing()
    {
        // По умолчанию macOS склеивает события движения под частоту кадров — для замера частоты опроса отключаем
        try
        {
            Services.Platform.Mac.ObjC.MsgBool(Services.Platform.Mac.ObjC.Class("NSEvent"),
                Services.Platform.Mac.ObjC.Sel("setMouseCoalescingEnabled:"), 0);
        }
        catch { /* ignore */ }
    }

    // =====================================================================
    // Дрожание и прямые линии
    // =====================================================================

    private Control LinesCard()
    {
        _lines.Cursor = new Cursor(StandardCursorType.Cross);
        _lines.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_lines).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            _strokePts.Clear();
            _stroke = new Polyline { Stroke = Trail, StrokeThickness = 2 };
            _lines.Children.Add(_stroke);
            AddPoint(e.GetPosition(_lines));
        };
        _lines.PointerMoved += (_, e) =>
        {
            if (_stroke == null) return;
            foreach (var p in e.GetIntermediatePoints(_lines)) AddPoint(p.Position);
        };
        _lines.PointerReleased += (_, _) =>
        {
            if (_stroke == null) return;
            AnalyzeStroke();
            _stroke = null;
        };

        var clear = Ui.MakeButton("MouseLinesClear", "", "ghost");
        clear.Click += (_, _) => { _lines.Children.Clear(); _lineResult.Text = ""; };

        return new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("MouseLinesTitle", ""),
                Ui.Text("MouseLinesDesc", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
                new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), Child = _lines },
                _lineResult,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { clear, _jitterBtn } },
                _jitter,
            },
        };
    }

    private void AddPoint(Point p)
    {
        if (_strokePts.Count > 0 && _strokePts[^1] == p) return;
        _strokePts.Add(p);
        _stroke!.Points = _strokePts.ToList();
    }

    private void AnalyzeStroke()
    {
        if (_strokePts.Count < 10) return;
        var a = _strokePts[0];
        var b = _strokePts[^1];
        var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        if (len < 80) return;

        // Отклонение от прямой через начало и конец (среднеквадратичное)
        double sum = 0;
        foreach (var p in _strokePts)
        {
            var d = Math.Abs((b.Y - a.Y) * p.X - (b.X - a.X) * p.Y + b.X * a.Y - b.Y * a.X) / len;
            sum += d * d;
        }
        var rms = Math.Sqrt(sum / _strokePts.Count);

        // «Выпрямление» (angle snapping): наклонная линия, а почти все шаги строго по горизонтали или вертикали
        var angle = Math.Abs(Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI) % 90;
        int steps = 0, axis = 0;
        for (int i = 1; i < _strokePts.Count; i++)
        {
            var dx = _strokePts[i].X - _strokePts[i - 1].X;
            var dy = _strokePts[i].Y - _strokePts[i - 1].Y;
            if (Math.Abs(dx) + Math.Abs(dy) < 3) continue;
            steps++;
            if (Math.Abs(dx) < 0.5 || Math.Abs(dy) < 0.5) axis++;
        }
        var snapping = angle is > 20 and < 70 && steps >= 15 && axis > steps * 0.8;
        _lineResult.Text = string.Format(Loc.T("MouseLineFmt"), angle, rms) + " " + Loc.T(snapping ? "MouseSnapYes" : "MouseSnapNo");
        _lineResult.Foreground = snapping ? Warn : Palette.Muted;
    }

    private void StartJitter()
    {
        _jitterCount = 0;
        _jitterUntil = DateTime.UtcNow.AddSeconds(5);
        _jitterBtn.IsEnabled = false;
        _jitter.Foreground = Palette.Muted;
    }

    // =====================================================================
    // DPI
    // =====================================================================

    private Control DpiCard()
    {
        var cm = Loc.T("UnitCm");
        _dpiDistance.ItemsSource = new[] { $"5 {cm}", $"10 {cm}", $"20 {cm}" };
        _dpiDistance.SelectedIndex = 1;
        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("MouseDpiTitle", ""),
                Ui.Text(RawMouse.Supported ? "MouseDpiDesc" : "MouseDpiOnlyWindows", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
            },
        };
        if (RawMouse.Supported)
        {
            body.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Children = { Ui.Text("MouseDpiDistance", 13, Palette.Muted).Also(t => t.VerticalAlignment = VerticalAlignment.Center), _dpiDistance, _dpiBtn },
            });
            body.Children.Add(_dpiResult);
        }
        return body;
    }

    private void ToggleDpi()
    {
        if (!_dpiRunning)
        {
            Interlocked.Exchange(ref _dpiSumX, 0);
            Interlocked.Exchange(ref _dpiSumY, 0);
            _dpiRunning = true;
            _dpiResult.Text = Loc.T("MouseDpiMoving");
            _dpiResult.Foreground = Palette.Muted;
        }
        else
        {
            _dpiRunning = false;
            var cm = new[] { 5.0, 10.0, 20.0 }[Math.Max(0, _dpiDistance.SelectedIndex)];
            var counts = Math.Sqrt((double)_dpiSumX * _dpiSumX + (double)_dpiSumY * _dpiSumY);
            if (counts < 50)
            {
                _dpiResult.Text = Loc.T("MouseDpiTooShort");
            }
            else
            {
                var dpi = counts / (cm / 2.54);
                var claimed = (double)(_dpiClaimed.Value ?? 800);
                var dev = (dpi / claimed - 1) * 100;
                InputResults.DpiMeasured = Math.Round(dpi);
                InputResults.DpiClaimed = claimed;
                _dpiResult.Text = string.Format(Loc.T("MouseDpiResultFmt"), dpi, claimed, dev);
                _dpiResult.Foreground = Math.Abs(dev) <= 10 ? Good : Math.Abs(dev) <= 20 ? Warn : Bad;
                InputResults.Notify();
            }
        }
        UpdateTexts();
    }

    // =====================================================================
    // Тачпад
    // =====================================================================

    private static readonly string[] GestureIds = ["tap", "scrollV", "scrollH", "pinch", "rotate", "swipe"];

    private Control TouchpadCard()
    {
        var pad = Pad("TouchpadHint", 170);
        pad.PointerPressed += (_, e) => { if (e.Pointer.Type == PointerType.Mouse) MarkGesture("tap"); };
        pad.PointerWheelChanged += (_, e) => { e.Handled = true; OnWheel(e.Delta, e.Timestamp, e.KeyModifiers); };
        pad.AddHandler(Gestures.PointerTouchPadGestureMagnifyEvent, (_, _) => MarkGesture("pinch"));
        pad.AddHandler(Gestures.PointerTouchPadGestureRotateEvent, (_, _) => MarkGesture("rotate"));
        pad.AddHandler(Gestures.PointerTouchPadGestureSwipeEvent, (_, _) => MarkGesture("swipe"));

        var list = new WrapPanel();
        foreach (var id in GestureIds)
        {
            var mark = new TextBlock { Text = "○", FontSize = 16, Width = 22, Foreground = Palette.Dim };
            _gestures[id] = mark;
            list.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 24, 8),
                Children = { mark, Ui.Text("Gesture_" + id, 13) },
            });
        }

        return new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Widgets.CardTitle("TouchpadTitle", ""),
                Ui.Text("TouchpadDesc", 13, Palette.Muted).Also(t => t.TextWrapping = TextWrapping.Wrap),
                pad,
                list,
                Ui.ResultBar("touchpad"),
            },
        };
    }

    private void MarkGesture(string id)
    {
        if (!InputResults.TouchpadGestures.Add(id)) return;
        if (_gestures.TryGetValue(id, out var m))
        {
            m.Text = "✓";
            m.Foreground = Good;
        }
        InputResults.Notify();
    }

    // =====================================================================

    private void Tick()
    {
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        _motion.Tick(now);
        _speedGraph.Push(_motion.CurrentSpeed);

        if (_jitterUntil is DateTime until && DateTime.UtcNow >= until)
        {
            _jitterUntil = null;
            _jitterBtn.IsEnabled = true;
            InputResults.JitterEvents = _jitterCount;
            _jitter.Text = _jitterCount == 0 ? Loc.T("MouseJitterNone") : string.Format(Loc.T("MouseJitterFmt"), _jitterCount);
            _jitter.Foreground = _jitterCount == 0 ? Good : _jitterCount < 5 ? Warn : Bad;
            InputResults.Notify();
        }
        else if (_jitterUntil is DateTime u2)
        {
            _jitter.Text = string.Format(Loc.T("MouseJitterWaitFmt"), Math.Max(0, (u2 - DateTime.UtcNow).TotalSeconds));
        }

        if (_motion.RatePeak > 0)
        {
            InputResults.PollPeakHz = Math.Round(_motion.RatePeak);
            InputResults.PollTypicalHz = _motion.RateTypical is double typ ? Math.Round(typ) : null;
        }
        if (_motion.PeakSpeed > 0)
        {
            InputResults.MaxSpeed = Math.Round(_motion.PeakSpeed, 1);
            InputResults.MaxSpeedInIps = RawMouse.Supported;
        }
        InputResults.SpinOuts = _motion.SpinOuts;
        InputResults.SpinOutSpeed = _motion.SpinOutSpeed;
        UpdateTexts();
    }

    private string Speed(double v) => RawMouse.Supported
        ? string.Format(Loc.T("MouseIpsFmt"), v, v * 0.0254)
        : string.Format(Loc.T("MousePxsFmt"), v);

    private void UpdateTexts()
    {
        _chatter.Text = InputResults.Chatter.ToString();
        _chatter.Foreground = InputResults.Chatter == 0 ? Palette.Text : Bad;
        _dbl.Text = InputResults.DoubleClicks.ToString();

        _wheelUp.Text = InputResults.WheelUp.ToString();
        _wheelDown.Text = InputResults.WheelDown.ToString();
        _wheelH.Text = $"{InputResults.WheelLeft} / {InputResults.WheelRight}";
        _wheelRev.Text = InputResults.WheelReversals.ToString();
        _wheelRev.Foreground = InputResults.WheelReversals == 0 ? Palette.Text : Warn;

        var hz = Loc.T("UnitHz");
        _rateNow.Text = _motion.RateNow > 0 ? $"{_motion.RateNow:0} {hz}" : "—";
        _ratePeak.Text = _motion.RatePeak > 0 ? MotionAnalyzer.Class(_motion.RateTypical ?? _motion.RatePeak, hz) : "—";
        _rateNote.Text = _motion.RatePeak > 0
            ? string.Format(Loc.T("MouseRateNoteFmt"), _motion.RatePeak, _motion.RateTypical ?? _motion.RatePeak)
            : "";
        _speedPeak.Text = _motion.PeakSpeed > 0 ? Speed(_motion.PeakSpeed) : "—";
        _spin.Text = _motion.SpinOuts.ToString();
        _spin.Foreground = _motion.SpinOuts == 0 ? Palette.Text : Bad;
        _speedNote.Text = _motion.SpinOuts > 0 && _motion.SpinOutSpeed is double s
            ? string.Format(Loc.T("MouseSpinNoteFmt"), Speed(s))
            : _motion.PeakSpeed > 0 ? Loc.T("MouseSpinNone") : "";
        _speedNote.Foreground = _motion.SpinOuts > 0 ? Bad : Palette.Muted;

        var label = ((StackPanel)_dpiBtn.Content!).Children[1] as TextBlock;
        if (label != null) label.Text = Loc.T(_dpiRunning ? "MouseDpiStop" : "MouseDpiStart");
    }

    private void ResetAll()
    {
        InputResults.Clicks.Clear();
        InputResults.Chatter = InputResults.DoubleClicks = 0;
        InputResults.WheelUp = InputResults.WheelDown = InputResults.WheelLeft = InputResults.WheelRight = InputResults.WheelReversals = 0;
        InputResults.PollPeakHz = InputResults.PollTypicalHz = InputResults.MaxSpeed = null;
        InputResults.SpinOuts = 0;
        InputResults.SpinOutSpeed = null;
        InputResults.JitterEvents = null;
        InputResults.TouchpadGestures.Clear();
        _motion.Reset();
        _speedGraph.Clear();
        _lastDown.Clear();
        _lastUp.Clear();
        _log.Children.Clear();
        _wheelStrip.Children.Clear();
        _wheelHist.Clear();
        _dblInfo.Text = _jitter.Text = _lineResult.Text = "";
        _lines.Children.Clear();
        foreach (var (tile, count, info) in _tiles.Values)
        {
            tile.Background = TileBg;
            count.Text = "0";
            info.Text = "";
            foreach (var t in ((StackPanel)tile.Child!).Children.OfType<TextBlock>()) t.Foreground = t == count ? Palette.Text : Palette.Muted;
        }
        foreach (var m in _gestures.Values) { m.Text = "○"; m.Foreground = Palette.Dim; }
        InputResults.Notify();
        UpdateTexts();
    }
}

internal static class ControlExtensions
{
    /// <summary>Настроить элемент прямо в инициализаторе.</summary>
    public static T Also<T>(this T value, Action<T> configure)
    {
        configure(value);
        return value;
    }
}
