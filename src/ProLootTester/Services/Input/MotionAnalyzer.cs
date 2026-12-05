namespace ProLootTester.Services.Input;

/// <summary>
/// Анализ движения мыши: частота опроса, скорость и срывы сенсора.
/// Срыв — это когда сенсор на большой скорости теряет поверхность: курсор резко «отскакивает» назад
/// без торможения или замирает и сразу продолжает с прежней скоростью. Рука так двигаться не может.
/// Принимает отсчёты из любого потока.
/// </summary>
public sealed class MotionAnalyzer
{
    private readonly object _lock = new();
    private readonly Queue<(double T, double Dx, double Dy)> _window = new();
    private readonly Queue<double> _times = new();
    private readonly List<double> _rates = [];
    private readonly bool _raw;
    private double _lastT = -1, _vx, _vy, _v, _pendingDropSpeed, _lastSpinT = -1;

    /// <param name="raw">Отсчёты — сырые пакеты мыши (Windows): по ним видны и паузы в пакетах.</param>
    public MotionAnalyzer(bool raw) => _raw = raw;

    /// <summary>Множитель «единиц на отсчёт»: 1/DPI — дюймы, 1 — пиксели.</summary>
    public double Scale { get; set; } = 1;

    public double PeakSpeed { get; private set; }
    public double CurrentSpeed { get; private set; }
    public int SpinOuts { get; private set; }
    public double? SpinOutSpeed { get; private set; }
    public double RateNow { get; private set; }
    public double RatePeak { get; private set; }
    public long Samples { get; private set; }

    /// <summary>Типичная частота: медиана замеров при непрерывном движении.</summary>
    public double? RateTypical
    {
        get
        {
            lock (_lock)
            {
                if (_rates.Count < 3) return null;
                var s = _rates.OrderBy(x => x).ToList();
                return s[s.Count / 2];
            }
        }
    }

    // Сырые пакеты — в дюймах в секунду (от 15 IPS), курсор — в пикселях в секунду
    private double FastThreshold => Math.Max(_raw ? 15 : 1500, PeakSpeed * 0.5);

    public void Reset()
    {
        lock (_lock)
        {
            _window.Clear(); _times.Clear(); _rates.Clear();
            _lastT = -1; _vx = _vy = _v = 0; _pendingDropSpeed = 0; _lastSpinT = -1;
            PeakSpeed = CurrentSpeed = RateNow = RatePeak = 0;
            SpinOuts = 0; SpinOutSpeed = null; Samples = 0;
        }
    }

    /// <summary>Отсчёт: время в секундах и смещение в отсчётах сенсора (или пикселях).</summary>
    public void Feed(double t, double dx, double dy)
    {
        if (dx == 0 && dy == 0) return;
        lock (_lock)
        {
            Samples++;
            var gap = _lastT < 0 ? double.MaxValue : t - _lastT;
            if (gap > 0.08)
            {
                // Новое движение: прошлое окно не продолжаем
                _window.Clear();
                _times.Clear();
                _vx = _vy = _v = 0;
            }

            dx *= Scale;
            dy *= Scale;
            var fast = FastThreshold;

            // Срыв 1: на большой скорости пакет в обратную сторону без торможения
            var d = Math.Sqrt(dx * dx + dy * dy);
            if (_v > fast && d > 0)
            {
                var cos = (dx * _vx + dy * _vy) / (d * _v);
                var dtInst = Math.Max(gap is > 0 and < 0.05 ? gap : 0.001, 0.0005);
                if (cos < -0.5 && d / dtInst > _v * 0.5) Spin(t, _v);
            }

            // Срыв 2 (только сырые пакеты): пауза в пакетах на полном ходу и продолжение на той же скорости
            if (_raw)
            {
                if (_pendingDropSpeed > 0)
                {
                    var resumed = d / Math.Max(gap, 0.0005);
                    if (resumed > _pendingDropSpeed * 0.6 && gap < 0.08) Spin(t, _pendingDropSpeed);
                    _pendingDropSpeed = 0;
                }
                if (gap is > 0.02 and < 0.08 && _v > fast) _pendingDropSpeed = _v;
            }

            _window.Enqueue((t, dx, dy));
            while (_window.Count > 1 && t - _window.Peek().T > 0.012) _window.Dequeue();
            if (_window.Count >= 2)
            {
                var first = _window.Peek();
                double sx = 0, sy = 0;
                foreach (var w in _window.Skip(1)) { sx += w.Dx; sy += w.Dy; }
                var span = Math.Max(t - first.T, 0.001);
                _vx = sx / span;
                _vy = sy / span;
                _v = Math.Sqrt(_vx * _vx + _vy * _vy);
                CurrentSpeed = _v;
                if (_v > PeakSpeed) PeakSpeed = _v;
            }

            _times.Enqueue(t);
            while (_times.Count > 0 && t - _times.Peek() > 0.5) _times.Dequeue();
            _lastT = t;
        }
    }

    private void Spin(double t, double speed)
    {
        if (_lastSpinT >= 0 && t - _lastSpinT < 0.25) return;
        _lastSpinT = t;
        SpinOuts++;
        SpinOutSpeed = SpinOutSpeed is double s ? Math.Min(s, speed) : speed;
    }

    /// <summary>Пересчитать частоту (из таймера интерфейса, раз в ~250 мс).</summary>
    public void Tick(double now)
    {
        lock (_lock)
        {
            // Частота считается только при непрерывном движении последние полсекунды
            var moving = _lastT >= 0 && now - _lastT < 0.03 && _times.Count > 20 && now - _times.Peek() > 0.4;
            if (!moving) { RateNow = 0; CurrentSpeed = _lastT >= 0 && now - _lastT < 0.05 ? CurrentSpeed : 0; return; }
            var span = _lastT - _times.Peek();
            RateNow = span > 0 ? (_times.Count - 1) / span : 0;
            _rates.Add(RateNow);
            if (_rates.Count > 400) _rates.RemoveAt(0);
            if (RateNow > RatePeak) RatePeak = RateNow;
        }
    }

    /// <summary>Округлить до стандартной частоты опроса.</summary>
    public static string Class(double hz, string unit)
    {
        int[] std = [125, 250, 500, 1000, 2000, 4000, 8000];
        var best = std.MinBy(s => Math.Abs(Math.Log(hz / s)));
        return Math.Abs(hz / best - 1) < 0.25 ? $"≈ {best} {unit}" : $"{hz:0} {unit}";
    }
}
