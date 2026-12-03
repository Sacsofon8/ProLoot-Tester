using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ProLootTester.Localization;

namespace ProLootTester.Tests;

public enum ScreenTestKind { Colors, Gradients, Motion }

/// <summary>Полноэкранное окно теста монитора. Клик / → — дальше, правый клик / ← — назад, Esc — выход.</summary>
public sealed class ScreenTestWindow : Window
{
    private sealed record Slide(Func<string> Name, Func<Control> Create);

    private readonly List<Slide> _slides;
    private readonly ContentControl _host = new();
    private readonly Border _hint;
    private readonly TextBlock _hintTitle = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _hintKeys = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };
    private DispatcherTimer? _hintTimer;
    private int _index;

    public ScreenTestWindow(ScreenTestKind kind)
    {
        Title = "ProLoot Tester";
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Black;
        Topmost = true;
        ShowInTaskbar = false;
        Cursor = new Cursor(StandardCursorType.None);

        _slides = kind switch
        {
            ScreenTestKind.Colors => ColorSlides(),
            ScreenTestKind.Gradients => GradientSlides(),
            _ => [new Slide(() => Loc.T("TestMotion"), () => new MotionTestControl())],
        };

        _hint = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E6141119")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2E2838")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 14),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 48),
            IsHitTestVisible = false,
            Child = new StackPanel { Spacing = 6, Children = { _hintTitle, _hintKeys } },
        };
        _hintTitle.Foreground = new SolidColorBrush(Color.Parse("#F1DC39"));
        _hintKeys.Foreground = new SolidColorBrush(Color.Parse("#B7AFC3"));

        Content = new Grid { Children = { _host, _hint } };

        KeyDown += OnKeyDown;
        PointerPressed += OnPointerPressed;
        Opened += (_, _) => ShowSlide(0);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Right or Key.Space or Key.Enter or Key.PageDown: Next(); break;
            case Key.Left or Key.Back or Key.PageUp: ShowSlide(_index - 1); break;
            case Key.H: ShowHint(!_hint.IsVisible ? 60 : 0); break;
        }
        e.Handled = true;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) ShowSlide(_index - 1);
        else Next();
    }

    private void Next()
    {
        if (_index >= _slides.Count - 1) Close();
        else ShowSlide(_index + 1);
    }

    private void ShowSlide(int index)
    {
        _index = Math.Clamp(index, 0, _slides.Count - 1);
        _host.Content = _slides[_index].Create();
        ShowHint(_index == 0 ? 3.5 : 1.5);
    }

    private void ShowHint(double seconds)
    {
        _hintTimer?.Stop();
        if (seconds <= 0) { _hint.IsVisible = false; return; }

        _hintTitle.Text = _slides.Count > 1
            ? $"{_index + 1} / {_slides.Count}  ·  {_slides[_index].Name()}"
            : _slides[_index].Name();
        _hintKeys.Text = Loc.T("ScreenHint");
        _hint.IsVisible = true;

        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _hintTimer.Tick += (_, _) => { _hint.IsVisible = false; _hintTimer?.Stop(); };
        _hintTimer.Start();
    }

    // ---------- Наборы экранов ----------

    private static Slide Solid(string key, Color c) =>
        new(() => Loc.T(key), () => new Border { Background = new SolidColorBrush(c) });

    private static List<Slide> ColorSlides() =>
    [
        Solid("SlideBlack", Colors.Black),
        Solid("SlideWhite", Colors.White),
        Solid("SlideRed", Color.FromRgb(255, 0, 0)),
        Solid("SlideGreen", Color.FromRgb(0, 255, 0)),
        Solid("SlideBlue", Color.FromRgb(0, 0, 255)),
        Solid("SlideGray", Color.FromRgb(128, 128, 128)),
        Solid("SlideCyan", Color.FromRgb(0, 255, 255)),
        Solid("SlideMagenta", Color.FromRgb(255, 0, 255)),
        Solid("SlideYellow", Color.FromRgb(255, 255, 0)),
    ];

    private static Slide Gradient(string colorKey, Color to) =>
        new(() => $"{Loc.T("Gradient")}: {Loc.T(colorKey)}", () => new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new GradientStop(Colors.Black, 0),
                    new GradientStop(to, 1),
                },
            },
        });

    /// <summary>Вертикальные полосы фиксированных уровней яркости.</summary>
    private static Slide Steps(string key, IReadOnlyList<byte> levels) =>
        new(() => Loc.T(key), () =>
        {
            var grid = new Grid();
            for (int i = 0; i < levels.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                var v = levels[i];
                var bar = new Border { Background = new SolidColorBrush(Color.FromRgb(v, v, v)) };
                Grid.SetColumn(bar, i);
                grid.Children.Add(bar);
            }
            return grid;
        });

    private static List<Slide> GradientSlides() =>
    [
        Gradient("SlideWhite", Colors.White),
        Gradient("SlideRed", Color.FromRgb(255, 0, 0)),
        Gradient("SlideGreen", Color.FromRgb(0, 255, 0)),
        Gradient("SlideBlue", Color.FromRgb(0, 0, 255)),
        Steps("SlideSteps", Enumerable.Range(0, 32).Select(i => (byte)Math.Round(i * 255.0 / 31)).ToArray()),
        Steps("SlideDarkSteps", Enumerable.Range(0, 17).Select(i => (byte)i).ToArray()),
        Steps("SlideLightSteps", Enumerable.Range(239, 17).Select(i => (byte)i).ToArray()),
    ];
}
