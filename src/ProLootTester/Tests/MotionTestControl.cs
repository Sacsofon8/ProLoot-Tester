using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ProLootTester.Localization;

namespace ProLootTester.Tests;

/// <summary>
/// Тест шлейфов: логотип летит с одной и той же скоростью (960 пикс/с),
/// но обновляется на каждом, каждом 2-м и каждом 4-м кадре.
/// </summary>
public sealed class MotionTestControl : Control
{
    private const double SpeedPxPerSec = 960;
    private static readonly int[] Divisors = [1, 2, 4];

    private static readonly Bitmap Logo = new(AssetLoader.Open(new Uri("avares://ProLootTester/Assets/logo.png")));
    private static readonly IBrush Bg = new SolidColorBrush(Color.Parse("#101014"));
    private static readonly IBrush BandA = new SolidColorBrush(Color.Parse("#1A1622"));
    private static readonly IBrush BandB = new SolidColorBrush(Color.Parse("#141119"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#F5F4F7"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#B7AFC3"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#F1DC39"));
    private static readonly Typeface Font = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _frame;
    private long _framesAtMark;
    private double _markTime;
    private double _fps = 60;
    private bool _running;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _running = true;
        RequestFrame();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _running = false;
        base.OnDetachedFromVisualTree(e);
    }

    private void RequestFrame()
    {
        if (_running) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan _)
    {
        _frame++;
        var t = _clock.Elapsed.TotalSeconds;
        if (t - _markTime >= 1)
        {
            _fps = (_frame - _framesAtMark) / (t - _markTime);
            _framesAtMark = _frame;
            _markTime = t;
        }
        InvalidateVisual();
        RequestFrame();
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        ctx.FillRectangle(Bg, new Rect(b.Size));

        var footerH = 56.0;
        var bandH = (b.Height - footerH) / Divisors.Length;
        var size = Math.Min(110, bandH * 0.55);
        var fps = Math.Max(_fps, 1);

        for (int i = 0; i < Divisors.Length; i++)
        {
            var y0 = i * bandH;
            ctx.FillRectangle(i % 2 == 0 ? BandA : BandB, new Rect(0, y0, b.Width, bandH));

            var div = Divisors[i];
            var quantized = _frame / div * div; // кадр, на котором объект последний раз сдвигался
            var travel = b.Width + size;
            var x = quantized / fps * SpeedPxPerSec % travel - size;
            ctx.DrawImage(Logo, new Rect(x, y0 + (bandH - size) / 2, size, size));

            DrawText(ctx, $"{fps / div:0} {Loc.T("FramesPerSec")}", 22, i == 0 ? AccentBrush : TextBrush, new Point(28, y0 + 18));
        }

        DrawText(ctx, $"{Loc.T("MeasuredFps")}: {fps:0} {Loc.T("FramesPerSec")}   ·   960 px/s", 15, MutedBrush,
            new Point(28, b.Height - footerH + 18));
    }

    private static void DrawText(DrawingContext ctx, string text, double size, IBrush brush, Point at)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush);
        ctx.DrawText(ft, at);
    }
}
