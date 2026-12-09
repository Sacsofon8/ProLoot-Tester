using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ProLootTester.Localization;
using ProLootTester.Services.Input;
using ProLootTester.UI;

namespace ProLootTester.Pages;

public enum TouchTestKind { Coverage, Multitouch, Accuracy, Pen }

/// <summary>Полноэкранный тест сенсорного экрана или пера. Выход — Esc или кнопка «Закрыть».</summary>
public sealed class TouchTestWindow : Window
{
    public TouchTestWindow(TouchTestKind kind)
    {
        Title = "ProLoot Tester";
        WindowState = WindowState.FullScreen;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Black;
        CanResize = false;

        var surface = new TouchSurface(kind);
        var close = new Button
        {
            Content = Loc.T("Close"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 16, 16, 0),
            Padding = new Thickness(24, 12),
            FontSize = 16,
        };
        close.Click += (_, _) => Close();
        Content = new Grid { Children = { surface, close } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => surface.Commit();
    }
}

/// <summary>Поверхность теста: рисует сетку, касания, мишени или штрихи пера.</summary>
internal sealed class TouchSurface : Control
{
    private const double Cell = 48;
    private static readonly IBrush CellOff = new SolidColorBrush(Color.Parse("#111112"));
    private static readonly IBrush CellOn = new SolidColorBrush(Color.Parse("#2F6B4D"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#262628")), 1);
    private static readonly Color[] FingerColors =
    [
        Color.Parse("#F1DC39"), Color.Parse("#4ADE80"), Color.Parse("#60A5FA"), Color.Parse("#F472B6"), Color.Parse("#FB923C"),
        Color.Parse("#A78BFA"), Color.Parse("#2DD4BF"), Color.Parse("#F87171"), Color.Parse("#FACC15"), Color.Parse("#34D399"),
    ];

    private readonly TouchTestKind _kind;
    private bool[,] _cells = new bool[0, 0];
    private int _cols, _rows, _covered;
    private readonly Dictionary<long, Point> _lastByPointer = [];
    private readonly Dictionary<long, (Point Pos, int Slot)> _active = [];
    private readonly List<(List<Point> Pts, Color C)> _trails = [];
    private readonly Dictionary<long, List<Point>> _trailOf = [];
    private int _maxPoints;
    private bool _touchSeen;

    // Точность
    private readonly List<Point> _targets = [];
    private readonly List<double> _errors = [];
    private int _target;

    // Перо
    private readonly List<(Point P, double W, bool Eraser)> _ink = [];
    private Point? _penLast;
    private double _pressure, _maxPressure, _tiltX, _tiltY;
    private bool _eraser, _barrel, _penSeen;
    private readonly HashSet<int> _levels = [];

    public TouchSurface(TouchTestKind kind)
    {
        _kind = kind;
        ClipToBounds = true;
        Focusable = true;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _cols = Math.Max(1, (int)Math.Ceiling(Bounds.Width / Cell));
        _rows = Math.Max(1, (int)Math.Ceiling(Bounds.Height / Cell));
        _cells = new bool[_cols, _rows];
        _covered = 0;
        _targets.Clear();
        foreach (var fy in new[] { 0.08, 0.5, 0.92 })
            foreach (var fx in new[] { 0.06, 0.5, 0.94 })
                _targets.Add(new Point(Bounds.Width * fx, Bounds.Height * fy));
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pt = e.GetCurrentPoint(this);
        Track(e.Pointer, pt, pressed: true);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        foreach (var p in e.GetIntermediatePoints(this)) Track(e.Pointer, p, pressed: false);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _active.Remove(e.Pointer.Id);
        _lastByPointer.Remove(e.Pointer.Id);
        _trailOf.Remove(e.Pointer.Id);
        _penLast = null;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _active.Remove(e.Pointer.Id);
        _lastByPointer.Remove(e.Pointer.Id);
        InvalidateVisual();
    }

    private void Track(IPointer pointer, PointerPoint p, bool pressed)
    {
        var contact = pointer.Type != PointerType.Mouse || p.Properties.IsLeftButtonPressed;
        if (pointer.Type == PointerType.Touch) _touchSeen = true;

        switch (_kind)
        {
            case TouchTestKind.Coverage:
                if (!contact) return;
                var last = _lastByPointer.TryGetValue(pointer.Id, out var l) ? l : p.Position;
                Paint(last, p.Position);
                _lastByPointer[pointer.Id] = p.Position;
                break;

            case TouchTestKind.Multitouch:
                if (!contact) return;
                if (!_active.TryGetValue(pointer.Id, out var a))
                {
                    var used = _active.Values.Select(v => v.Slot).ToHashSet();
                    var slot = Enumerable.Range(0, 100).First(i => !used.Contains(i));
                    _active[pointer.Id] = (p.Position, slot);
                    var pts = new List<Point> { p.Position };
                    _trails.Add((pts, FingerColors[slot % FingerColors.Length]));
                    _trailOf[pointer.Id] = pts;
                    _maxPoints = Math.Max(_maxPoints, _active.Count);
                }
                else
                {
                    _active[pointer.Id] = (p.Position, a.Slot);
                    if (_trailOf.TryGetValue(pointer.Id, out var trail)) trail.Add(p.Position);
                }
                break;

            case TouchTestKind.Accuracy:
                if (!pressed || _target >= _targets.Count) return;
                var t = _targets[_target];
                _errors.Add(Math.Sqrt((p.Position.X - t.X) * (p.Position.X - t.X) + (p.Position.Y - t.Y) * (p.Position.Y - t.Y)));
                _target++;
                break;

            case TouchTestKind.Pen:
                var props = p.Properties;
                if (pointer.Type == PointerType.Pen) _penSeen = true;
                _pressure = props.Pressure;
                _tiltX = props.XTilt;
                _tiltY = props.YTilt;
                _eraser = props.IsEraser || props.IsInverted;
                _barrel = _barrel || props.IsBarrelButtonPressed;
                if (contact && _pressure > 0)
                {
                    _maxPressure = Math.Max(_maxPressure, _pressure);
                    _levels.Add((int)Math.Round(_pressure * 1000));
                    var w = pointer.Type == PointerType.Pen ? 1 + _pressure * 14 : 3;
                    if (_penLast is Point from) _ink.Add((from, w, _eraser));
                    _ink.Add((p.Position, w, _eraser));
                    _penLast = p.Position;
                }
                else _penLast = null;
                break;
        }
        InvalidateVisual();
    }

    private void Paint(Point a, Point b)
    {
        var dist = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        var steps = Math.Max(1, (int)(dist / (Cell / 3)));
        for (int i = 0; i <= steps; i++)
        {
            var x = a.X + (b.X - a.X) * i / steps;
            var y = a.Y + (b.Y - a.Y) * i / steps;
            int cx = (int)(x / Cell), cy = (int)(y / Cell);
            if (cx < 0 || cy < 0 || cx >= _cols || cy >= _rows || _cells[cx, cy]) continue;
            _cells[cx, cy] = true;
            _covered++;
        }
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        ctx.FillRectangle(Brushes.Black, new Rect(0, 0, w, h));
        string status;

        switch (_kind)
        {
            case TouchTestKind.Coverage:
                for (int x = 0; x < _cols; x++)
                    for (int y = 0; y < _rows; y++)
                    {
                        var r = new Rect(x * Cell, y * Cell, Cell, Cell);
                        ctx.FillRectangle(_cells[x, y] ? CellOn : CellOff, r);
                        ctx.DrawRectangle(GridPen, r);
                    }
                status = string.Format(Loc.T("TouchCoverageFmt"), Pct());
                break;

            case TouchTestKind.Multitouch:
                foreach (var (pts, c) in _trails.TakeLast(60))
                {
                    var pen = new Pen(new SolidColorBrush(c, 0.5), 3);
                    for (int i = 1; i < pts.Count; i++) ctx.DrawLine(pen, pts[i - 1], pts[i]);
                }
                foreach (var (pos, slot) in _active.Values)
                {
                    var c = FingerColors[slot % FingerColors.Length];
                    ctx.DrawEllipse(new SolidColorBrush(c, 0.35), new Pen(new SolidColorBrush(c), 3), pos, 46, 46);
                    var ft = new FormattedText((slot + 1).ToString(), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 28, Brushes.White);
                    ctx.DrawText(ft, new Point(pos.X - ft.Width / 2, pos.Y - 90));
                }
                status = string.Format(Loc.T("TouchMultiFmt"), _active.Count, _maxPoints);
                break;

            case TouchTestKind.Accuracy:
                if (_target < _targets.Count)
                {
                    var t = _targets[_target];
                    var pen = new Pen(Palette.Accent, 2);
                    ctx.DrawEllipse(null, pen, t, 24, 24);
                    ctx.DrawEllipse(null, pen, t, 8, 8);
                    ctx.DrawLine(pen, new Point(t.X - 36, t.Y), new Point(t.X + 36, t.Y));
                    ctx.DrawLine(pen, new Point(t.X, t.Y - 36), new Point(t.X, t.Y + 36));
                    status = string.Format(Loc.T("TouchAccuracyStepFmt"), _target + 1, _targets.Count);
                }
                else
                {
                    status = _errors.Count > 0 ? string.Format(Loc.T("TouchAccuracyDoneFmt"), _errors.Average(), _errors.Max()) : "";
                }
                break;

            default:
                for (int i = 1; i < _ink.Count; i += 2)
                {
                    var (p, wd, er) = _ink[i];
                    var (p0, _, _) = _ink[i - 1];
                    ctx.DrawLine(new Pen(er ? Brushes.Black : Palette.Accent, wd, lineCap: PenLineCap.Round), p0, p);
                }
                status = _penSeen
                    ? string.Format(Loc.T("PenStatusFmt"), _pressure * 100, _maxPressure * 100, _levels.Count, _tiltX, _tiltY,
                        Loc.T(_eraser ? "Yes" : "No"), Loc.T(_barrel ? "Yes" : "No"))
                    : Loc.T("PenWaiting");
                break;
        }

        var hint = Loc.T(_kind switch
        {
            TouchTestKind.Coverage => "TouchCoverageHint",
            TouchTestKind.Multitouch => "TouchMultiHint",
            TouchTestKind.Accuracy => "TouchAccuracyHint",
            _ => "PenHint",
        });
        var text = new FormattedText(status + "\n" + hint, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 17, Brushes.White)
        {
            MaxTextWidth = Math.Max(200, w - 260),
        };
        var box = new Rect(16, 16, text.Width + 28, text.Height + 20);
        ctx.FillRectangle(new SolidColorBrush(Colors.Black, 0.65), box);
        ctx.DrawText(text, new Point(30, 26));
    }

    private double Pct() => _cols * _rows == 0 ? 0 : _covered * 100.0 / (_cols * _rows);

    /// <summary>Сохранить замеры в общий отчёт.</summary>
    public void Commit()
    {
        switch (_kind)
        {
            case TouchTestKind.Coverage when _covered > 0:
                InputResults.TouchCoveragePct = Math.Round(Pct(), 1);
                break;
            case TouchTestKind.Multitouch when _maxPoints > 0 && _touchSeen:
                InputResults.TouchMaxPoints = Math.Max(InputResults.TouchMaxPoints, _maxPoints);
                break;
            case TouchTestKind.Accuracy when _errors.Count > 0:
                InputResults.TouchAccuracyPx = Math.Round(_errors.Average(), 1);
                break;
            case TouchTestKind.Pen when _penSeen:
                InputResults.PenSeen = true;
                InputResults.PenMaxPressure = Math.Max(InputResults.PenMaxPressure, _maxPressure);
                InputResults.PenEraser |= _eraser || _ink.Any(i => i.Eraser);
                InputResults.PenBarrel |= _barrel;
                break;
        }
        InputResults.Notify();
    }
}
