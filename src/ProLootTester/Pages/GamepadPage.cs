using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;
using ProLootTester.Services.Input;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>
/// Раздел «Геймпад» (SDL2): кнопки, стики с дрейфом, курки, вибрация, гироскоп и тачпад.
/// Работает с Xbox, PlayStation, Switch Pro и другими контроллерами в Windows, macOS и Linux.
/// </summary>
public sealed unsafe class GamepadPage : UserControl
{
    private static IBrush TileBg => Palette.Raised;
    private static IBrush TileDone => Palette.GoodSoft;
    private static IBrush TileDown => Palette.AccentFill;
    private static IBrush DarkText => Palette.OnAccent;
    private static IBrush Good => new SolidColorBrush(Palette.GoodColor);
    private static IBrush Warn => new SolidColorBrush(Palette.WarnColor);
    private static IBrush Bad => new SolidColorBrush(Palette.BadColor);

    // Порядок и номера — как в SDL_GameControllerButton
    private static readonly (int Id, string Key)[] Buttons =
    [
        (0, "A"), (1, "B"), (2, "X"), (3, "Y"), (9, "LB"), (10, "RB"), (7, "L3"), (8, "R3"),
        (11, "↑"), (12, "↓"), (13, "←"), (14, "→"), (4, "Back"), (6, "Start"), (5, "Guide"),
        (15, "Misc"), (20, "Touchpad"), (16, "P1"), (17, "P2"), (18, "P3"), (19, "P4"),
    ];

    private readonly WrapPanel _devices = new();
    private readonly TextBlock _info = new() { FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap };
    private readonly Border _empty = Ui.EmptyState(Glyphs.Gamepad, "PadEmptyTitle", "PadEmptyText");
    private Border _statusCard = null!;
    private readonly WrapPanel _buttonPanel = new();
    private readonly Dictionary<int, (Border Tile, TextBlock Label)> _tiles = [];
    private readonly HashSet<int> _tested = [];
    private readonly Stick _left = new(), _right = new();
    private readonly TextBlock _leftText = Small(), _rightText = Small();
    private readonly ProgressBar _lt = Bar(), _rt = Bar();
    private readonly TextBlock _ltText = Small(), _rtText = Small();
    private readonly TextBlock _sensors = Small();
    private readonly TextBlock _touch = Small();
    private readonly Button _driftBtn;
    private readonly TextBlock _drift = Small();
    private readonly StackPanel _body;

    private readonly Dictionary<int, IntPtr> _open = [];
    private int _current = -1;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private DateTime? _driftUntil;
    private readonly List<(double L, double R)> _driftSamples = [];

    public GamepadPage()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 24),
            Children = { Ui.IconBadge(Glyphs.Gamepad, 44), Ui.PageTitle("NavGamepad", "GamepadSubtitle") },
        };

        var rumbleLow = Ui.MakeButton("PadRumbleLow", "", "ghost");
        rumbleLow.Click += (_, _) => Rumble(0xFFFF, 0, triggers: false);
        var rumbleHigh = Ui.MakeButton("PadRumbleHigh", "", "ghost");
        rumbleHigh.Click += (_, _) => Rumble(0, 0xFFFF, triggers: false);
        var rumbleTrig = Ui.MakeButton("PadRumbleTriggers", "", "ghost");
        rumbleTrig.Click += (_, _) => Rumble(0xFFFF, 0xFFFF, triggers: true);
        _driftBtn = Ui.MakeButton("PadDriftStart", "", "ghost");
        _driftBtn.Click += (_, _) => { _driftSamples.Clear(); _driftUntil = DateTime.UtcNow.AddSeconds(3); _driftBtn.IsEnabled = false; };

        foreach (var (id, key) in Buttons)
        {
            var label = new TextBlock { Text = key, FontSize = 14, FontWeight = FontWeight.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var tile = new Border
            {
                Width = 74, Height = 48, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(10),
                Background = TileBg, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), Child = label,
            };
            _tiles[id] = (tile, label);
            _buttonPanel.Children.Add(tile);
        }

        Control StickBox(string key, Stick s, TextBlock t) => new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 0, 32, 0),
            Children = { Ui.Text(key, 13, Palette.Muted), s, t },
        };
        Control TriggerBox(string key, ProgressBar b, TextBlock t) => new StackPanel
        {
            Spacing = 8,
            Width = 220,
            Margin = new Thickness(0, 0, 32, 0),
            Children = { Ui.Text(key, 13, Palette.Muted), b, t },
        };

        _body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Ui.Card(new StackPanel { Spacing = 12, Children = { Widgets.CardTitle("PadButtons", Glyphs.Gamepad), Ui.Text("PadButtonsDesc", 13, Palette.Muted).Also(x => x.TextWrapping = TextWrapping.Wrap), _buttonPanel } }),
                Ui.Card(new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        Widgets.CardTitle("PadSticks", ""),
                        Ui.Text("PadSticksDesc", 13, Palette.Muted).Also(x => x.TextWrapping = TextWrapping.Wrap),
                        new WrapPanel { Children = { StickBox("PadLeftStick", _left, _leftText), StickBox("PadRightStick", _right, _rightText) } },
                        new WrapPanel { Children = { TriggerBox("PadLT", _lt, _ltText), TriggerBox("PadRT", _rt, _rtText) } },
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _driftBtn, _drift } },
                    },
                }),
                Ui.Card(new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        Widgets.CardTitle("PadExtras", "\uF107"),
                        new WrapPanel { Children = { rumbleLow.Also(b => b.Margin = new Thickness(0, 0, 8, 8)), rumbleHigh.Also(b => b.Margin = new Thickness(0, 0, 8, 8)), rumbleTrig } },
                        _sensors,
                        _touch,
                    },
                }),
                Ui.ResultBar("gamepad"),
            },
        };

        _statusCard = Ui.Card(new StackPanel { Spacing = 12, Children = { _devices, _info, _status } });
        _empty.IsVisible = false;

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(32, 32, 32, 32),
                Spacing = 12,
                Children = { header, _statusCard, _empty, _body },
            },
        };

        _timer.Tick += (_, _) => Poll();
        AttachedToVisualTree += (_, _) =>
        {
            if (!Sdl.EnsureInit())
            {
                _status.Text = string.Format(Loc.T("PadNoSdlFmt"), Sdl.InitError);
                _status.Foreground = Bad;
                _body.IsVisible = false;
                return;
            }
            _timer.Start();
        };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        Loc.Changed += () => { _lastDeviceSig = ""; };
    }

    private static TextBlock Small() => new() { FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };

    private static ProgressBar Bar() => new() { Minimum = 0, Maximum = 100, Height = 12, Width = 220 };

    private string _lastDeviceSig = "";

    private void Poll()
    {
        try
        {
            Sdl.SDL_PumpEvents();
            Sdl.SDL_GameControllerUpdate();
            Sdl.SDL_FlushEvents(0, 0xFFFF);

            // Подключение и отключение
            var n = Sdl.SDL_NumJoysticks();
            for (int i = 0; i < n; i++)
            {
                if (Sdl.SDL_IsGameController(i) == 0) continue;
                var id = Sdl.SDL_JoystickGetDeviceInstanceID(i);
                if (_open.ContainsKey(id)) continue;
                var c = Sdl.SDL_GameControllerOpen(i);
                if (c == IntPtr.Zero) continue;
                _open[id] = c;
                Sdl.SDL_GameControllerSetSensorEnabled(c, 1, 1);
                Sdl.SDL_GameControllerSetSensorEnabled(c, 2, 1);
            }
            foreach (var (id, c) in _open.ToList())
                if (Sdl.SDL_GameControllerGetAttached(c) == 0)
                {
                    Sdl.SDL_GameControllerClose(c);
                    _open.Remove(id);
                }
            if (!_open.ContainsKey(_current)) _current = _open.Count > 0 ? _open.Keys.First() : -1;

            var sig = string.Join(",", _open.Keys) + ":" + _current;
            if (sig != _lastDeviceSig) { _lastDeviceSig = sig; RebuildDevices(); }

            _body.IsVisible = _current >= 0;
            _empty.IsVisible = _current < 0;
            _statusCard.IsVisible = _current >= 0;
            if (_current < 0)
            {
                _status.Text = "";
                return;
            }
            _status.Text = "";
            Read(_open[_current]);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            _timer.Stop();
        }
    }

    private void RebuildDevices()
    {
        _devices.Children.Clear();
        foreach (var (id, c) in _open)
        {
            var b = new Button { Content = Name(c), Margin = new Thickness(0, 0, 8, 8) };
            b.Classes.Add("pill");
            Ui.SetClass(b, "active", id == _current);
            var captured = id;
            b.Click += (_, _) => { _current = captured; _tested.Clear(); ResetTiles(); _lastDeviceSig = ""; };
            _devices.Children.Add(b);
        }
        if (_current >= 0) UpdateInfo(_open[_current]);
        else _info.Text = "";
    }

    private static string Name(IntPtr c) => Marshal.PtrToStringUTF8(Sdl.SDL_GameControllerName(c)) ?? "Gamepad";

    private void UpdateInfo(IntPtr c)
    {
        var type = Sdl.SDL_GameControllerGetType(c) switch
        {
            1 => "Xbox 360", 2 => "Xbox One / Series", 3 => "PlayStation 3", 4 => "PlayStation 4 (DualShock 4)",
            5 => "Nintendo Switch Pro", 7 => "PlayStation 5 (DualSense)", 11 or 12 or 13 => "Joy-Con", 6 => Loc.T("PadVirtual"),
            _ => Loc.T("PadGeneric"),
        };
        var power = Sdl.SDL_JoystickCurrentPowerLevel(Sdl.SDL_GameControllerGetJoystick(c)) switch
        {
            0 => Loc.T("PadBatEmpty"), 1 => Loc.T("PadBatLow"), 2 => Loc.T("PadBatMedium"), 3 => Loc.T("PadBatFull"),
            4 => Loc.T("PadWired"), _ => Loc.T("PadBatUnknown"),
        };
        var extras = new List<string>();
        if (Sdl.SDL_GameControllerHasSensor(c, 2) != 0) extras.Add(Loc.T("PadGyro"));
        if (Sdl.SDL_GameControllerHasSensor(c, 1) != 0) extras.Add(Loc.T("PadAccel"));
        if (Sdl.SDL_GameControllerGetNumTouchpads(c) > 0) extras.Add(Loc.T("PadTouchpad"));
        if (Sdl.SDL_GameControllerHasLED(c) != 0) extras.Add(Loc.T("PadLed"));
        _info.Text = string.Format(Loc.T("PadInfoFmt"), type, power, extras.Count > 0 ? string.Join(", ", extras) : "—");

        foreach (var (id, _) in Buttons)
            _tiles[id].Tile.IsVisible = Sdl.SDL_GameControllerHasButton(c, id) != 0;
        InputResults.GamepadName = Name(c);
        InputResults.GamepadButtonsTotal = Buttons.Count(b => Sdl.SDL_GameControllerHasButton(c, b.Id) != 0);
        InputResults.Notify();
    }

    private void Read(IntPtr c)
    {
        foreach (var (id, _) in Buttons)
        {
            var (tile, label) = _tiles[id];
            if (!tile.IsVisible) continue;
            var down = Sdl.SDL_GameControllerGetButton(c, id) != 0;
            if (down && _tested.Add(id))
            {
                InputResults.GamepadButtonsTested = _tested.Count;
                InputResults.Notify();
            }
            tile.Background = down ? TileDown : _tested.Contains(id) ? TileDone : TileBg;
            label.Foreground = down ? DarkText : Palette.Text;
        }

        static double Ax(IntPtr c, int a) => Math.Clamp(Sdl.SDL_GameControllerGetAxis(c, a) / 32767.0, -1, 1);
        double lx = Ax(c, 0), ly = Ax(c, 1), rx = Ax(c, 2), ry = Ax(c, 3);
        double lt = Math.Max(0, Ax(c, 4)), rt = Math.Max(0, Ax(c, 5));
        _left.Set(lx, ly);
        _right.Set(rx, ry);
        var lm = Math.Sqrt(lx * lx + ly * ly);
        var rm = Math.Sqrt(rx * rx + ry * ry);
        _leftText.Text = string.Format(Loc.T("PadStickFmt"), lx, ly, lm * 100, _left.MaxRadius * 100);
        _rightText.Text = string.Format(Loc.T("PadStickFmt"), rx, ry, rm * 100, _right.MaxRadius * 100);
        _lt.Value = lt * 100;
        _rt.Value = rt * 100;
        _ltText.Text = $"{lt * 100:0} %";
        _rtText.Text = $"{rt * 100:0} %";

        // Дрейф: среднее отклонение стиков в покое за 3 секунды
        if (_driftUntil is DateTime until)
        {
            _driftSamples.Add((lm, rm));
            if (DateTime.UtcNow >= until)
            {
                _driftUntil = null;
                _driftBtn.IsEnabled = true;
                var l = _driftSamples.Count > 0 ? _driftSamples.Average(s => s.L) : 0;
                var r = _driftSamples.Count > 0 ? _driftSamples.Average(s => s.R) : 0;
                InputResults.LeftDrift = Math.Round(l * 100, 1);
                InputResults.RightDrift = Math.Round(r * 100, 1);
                var worst = Math.Max(l, r);
                _drift.Text = string.Format(Loc.T("PadDriftFmt"), l * 100, r * 100) + " " +
                    Loc.T(worst < 0.05 ? "PadDriftOk" : worst < 0.12 ? "PadDriftWarn" : "PadDriftBad");
                _drift.Foreground = worst < 0.05 ? Good : worst < 0.12 ? Warn : Bad;
                InputResults.Notify();
            }
            else _drift.Text = Loc.T("PadDriftWait");
        }

        // Гироскоп и акселерометр
        var lines = new List<string>();
        var data = stackalloc float[3];
        if (Sdl.SDL_GameControllerHasSensor(c, 2) != 0 && Sdl.SDL_GameControllerGetSensorData(c, 2, data, 3) == 0)
            lines.Add(string.Format(Loc.T("PadGyroFmt"), data[0], data[1], data[2]));
        if (Sdl.SDL_GameControllerHasSensor(c, 1) != 0 && Sdl.SDL_GameControllerGetSensorData(c, 1, data, 3) == 0)
            lines.Add(string.Format(Loc.T("PadAccelFmt"), data[0], data[1], data[2]));
        _sensors.Text = string.Join("\n", lines);

        // Тачпад (DualShock 4, DualSense)
        var touch = new List<string>();
        for (int tp = 0; tp < Sdl.SDL_GameControllerGetNumTouchpads(c); tp++)
            for (int f = 0; f < Sdl.SDL_GameControllerGetNumTouchpadFingers(c, tp); f++)
            {
                byte state; float x, y, p;
                if (Sdl.SDL_GameControllerGetTouchpadFinger(c, tp, f, &state, &x, &y, &p) == 0 && state != 0)
                    touch.Add(string.Format(Loc.T("PadTouchFmt"), f + 1, x * 100, y * 100));
            }
        _touch.Text = touch.Count > 0 ? string.Join("   ", touch) : Sdl.SDL_GameControllerGetNumTouchpads(c) > 0 ? Loc.T("PadTouchIdle") : "";
    }

    private void Rumble(ushort low, ushort high, bool triggers)
    {
        if (_current < 0) return;
        var c = _open[_current];
        var ok = triggers
            ? Sdl.SDL_GameControllerRumbleTriggers(c, low, high, 700) == 0
            : Sdl.SDL_GameControllerRumble(c, low, high, 700) == 0;
        _status.Text = ok ? "" : Loc.T(triggers ? "PadNoTriggerRumble" : "PadNoRumble");
        _status.Foreground = Warn;
    }

    private void ResetTiles()
    {
        foreach (var (tile, label) in _tiles.Values) { tile.Background = TileBg; label.Foreground = Palette.Text; }
        _left.Reset();
        _right.Reset();
    }

    /// <summary>Круг стика: точка — текущее положение, след — где стик уже побывал (видно, достаёт ли он до края).</summary>
    private sealed class Stick : Canvas
    {
        private const double Size = 150;
        private readonly Ellipse _dot = new() { Width = 14, Height = 14, Fill = new SolidColorBrush(Palette.AccentColor) };
        private readonly Polyline _trail = new() { Stroke = Palette.GoodSoft, StrokeThickness = 2 };
        private readonly List<Point> _pts = [];
        public double MaxRadius { get; private set; }

        public Stick()
        {
            Width = Height = Size;
            Children.Add(new Ellipse { Width = Size, Height = Size, Stroke = Palette.Line, StrokeThickness = 2, Fill = Palette.Inset });
            Children.Add(new Ellipse { Width = Size * 0.1, Height = Size * 0.1, Stroke = Palette.Line, StrokeThickness = 1, [LeftProperty] = Size * 0.45, [TopProperty] = Size * 0.45 });
            Children.Add(_trail);
            Children.Add(_dot);
            Set(0, 0);
        }

        public void Set(double x, double y)
        {
            var px = Size / 2 + x * (Size / 2 - 7);
            var py = Size / 2 + y * (Size / 2 - 7);
            SetLeft(_dot, px - 7);
            SetTop(_dot, py - 7);
            var r = Math.Sqrt(x * x + y * y);
            if (r > MaxRadius) MaxRadius = Math.Min(r, 1.5);
            if (r > 0.3)
            {
                _pts.Add(new Point(px, py));
                if (_pts.Count > 600) _pts.RemoveAt(0);
                _trail.Points = _pts.ToList();
            }
        }

        public void Reset()
        {
            _pts.Clear();
            _trail.Points = [];
            MaxRadius = 0;
        }
    }
}
