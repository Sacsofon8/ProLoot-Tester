using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ProLootTester.UI;

/// <summary>Маленький график последних значений (для плиток датчиков).</summary>
public sealed class Sparkline : Control
{
    private readonly List<double> _values = [];
    private readonly int _capacity;
    // null — нейтральный цвет текущей темы (берётся при отрисовке, поэтому смена темы подхватывается)
    private Color? _color;

    public Sparkline(int capacity = 120)
    {
        _capacity = capacity;
        Height = 44;
    }

    public void SetColor(Color c)
    {
        _color = c;
        InvalidateVisual();
    }

    /// <summary>Нейтральная линия: основной текст темы, полупрозрачный.</summary>
    public void SetNeutral()
    {
        _color = null;
        InvalidateVisual();
    }

    public void Push(double v)
    {
        _values.Add(v);
        if (_values.Count > _capacity) _values.RemoveAt(0);
        InvalidateVisual();
    }

    public void Clear()
    {
        _values.Clear();
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        if (_values.Count < 2 || b.Width <= 0 || b.Height <= 0) return;

        var min = _values.Min();
        var max = _values.Max();
        if (max - min < 1) { max += 0.5; min -= 0.5; }
        var pad = (max - min) * 0.15;
        min -= pad; max += pad;

        var step = b.Width / (_capacity - 1);
        var x0 = b.Width - step * (_values.Count - 1);
        Point P(int i) => new(x0 + i * step, b.Height - (_values[i] - min) / (max - min) * b.Height);

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(x0, b.Height), true);
            for (int i = 0; i < _values.Count; i++) g.LineTo(P(i));
            g.LineTo(new Point(b.Width, b.Height));
            g.EndFigure(true);
        }
        var c = _color ?? Palette.TextColor;
        double strokeOpacity = _color == null ? 0.55 : 1.0;
        ctx.DrawGeometry(new SolidColorBrush(c, _color == null ? 0.05 : 0.08), null, area);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(P(0), false);
            for (int i = 1; i < _values.Count; i++) g.LineTo(P(i));
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(c, strokeOpacity), 2), line);
    }
}
