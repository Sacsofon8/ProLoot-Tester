using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ProLootTester.Localization;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>
/// Раздел «Клавиатура». Клавиши определяются по физическому коду (PhysicalKey),
/// поэтому тест не зависит от раскладки (RU/EN/KZ).
/// </summary>
public sealed class KeyboardPage : UserControl
{
    private sealed record KeyDef(string Code, string Label, double X, double Y, double W, double H = 1);

    private const double U = 54; // размер 1 клавиши в пикселях до масштабирования

    private static readonly IBrush IdleBg = new SolidColorBrush(Color.Parse("#1E1927"));
    private static readonly IBrush IdleBorder = new SolidColorBrush(Color.Parse("#2E2838"));
    private static readonly IBrush IdleText = new SolidColorBrush(Color.Parse("#B7AFC3"));
    private static readonly IBrush DoneBg = new SolidColorBrush(Color.Parse("#3A2550"));
    private static readonly IBrush DoneBorder = new SolidColorBrush(Color.Parse("#A07AB3"));
    private static readonly IBrush DoneText = new SolidColorBrush(Color.Parse("#F5F4F7"));
    private static readonly IBrush DownBg = new SolidColorBrush(Color.Parse("#F1DC39"));
    private static readonly IBrush DownText = new SolidColorBrush(Color.Parse("#21172B"));

    private readonly Dictionary<string, Border> _keys = [];
    private readonly HashSet<string> _tested = [];
    private readonly HashSet<string> _down = [];
    private readonly HashSet<string> _extra = [];
    private readonly WrapPanel _extraPanel = new();
    private readonly StackPanel _extraRow;
    private readonly TextBlock _counter = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _last = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private string _lastText = "";
    private TopLevel? _top;

    public KeyboardPage()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(0, 0, 0, 22),
            Children = { Ui.IconBadge(Glyphs.Keyboard, 44), Ui.PageTitle("NavKeyboard", "KeyboardSubtitle") },
        };

        var reset = Ui.MakeButton("ResetTest", Glyphs.Refresh, "ghost");
        reset.Click += (_, _) => Reset();

        _last.Foreground = Palette.Muted;
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(reset, Dock.Right);
        toolbar.Children.Add(reset);
        toolbar.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 24,
            Children = { _counter, _last },
        });

        // Схема клавиатуры
        // В macOS — раскладка клавиатуры MacBook (⌘, ⌥, ⌃), без цифрового блока
        var mac = OperatingSystem.IsMacOS();
        var canvas = new Canvas { Width = (mac ? 15 : 22.5) * U, Height = 6.25 * U };
        foreach (var k in mac ? MacLayout() : Layout())
        {
            var label = new TextBlock
            {
                Text = k.Label,
                FontSize = k.Label.Length > 4 ? 11 : 13,
                FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            };
            var key = new Border
            {
                Width = k.W * U - 5,
                Height = k.H * U - 5,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Child = label,
            };
            Canvas.SetLeft(key, k.X * U);
            Canvas.SetTop(key, k.Y * U);
            canvas.Children.Add(key);
            _keys[k.Code] = key;
            Paint(k.Code);
        }

        var keyboardCard = Ui.Card(new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.Both,
            MaxHeight = 420,
            Child = canvas,
        });
        keyboardCard.Padding = new Thickness(22);

        // Легенда
        var legend = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 22,
            Margin = new Thickness(2, 14, 0, 0),
            Children =
            {
                LegendItem(IdleBg, IdleBorder, "LegendIdle"),
                LegendItem(DownBg, DownBg, "LegendDown"),
                LegendItem(DoneBg, DoneBorder, "LegendDone"),
            },
        };

        var extraTitle = Ui.Text("ExtraKeys", 13, Palette.Muted);
        extraTitle.VerticalAlignment = VerticalAlignment.Center;
        _extraRow = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(2, 16, 0, 0),
            IsVisible = false,
            Children = { extraTitle, _extraPanel },
        };

        var note = Ui.Text(mac ? "KeyboardNoteMac" : "KeyboardNote", 13, Palette.Dim);
        note.Margin = new Thickness(2, 16, 0, 0);
        note.MaxWidth = 900;
        note.HorizontalAlignment = HorizontalAlignment.Left;

        var result = Ui.ResultBar("keyboard");
        result.Margin = new Thickness(0, 18, 0, 0);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(36, 30, 36, 30),
                Children = { header, toolbar, keyboardCard, legend, _extraRow, note, result },
            },
        };

        Loc.Changed += UpdateTexts;
        UpdateTexts();
    }

    // ---------- Перехват клавиш, пока раздел открыт ----------

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top == null) return;
        _top.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        _top.AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (_top is Window w) w.Deactivated += OnDeactivated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_top != null)
        {
            _top.RemoveHandler(KeyDownEvent, OnKeyDown);
            _top.RemoveHandler(KeyUpEvent, OnKeyUp);
            if (_top is Window w) w.Deactivated -= OnDeactivated;
        }
        _top = null;
        ReleaseAll();
        base.OnDetachedFromVisualTree(e);
    }

    private static string CodeOf(KeyEventArgs e)
    {
        var code = e.PhysicalKey.ToString();
        return code == "None" ? e.Key.ToString() : code;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Alt+F4 оставляем системе, чтобы окно можно было закрыть.
        if (e.Key == Key.F4 && e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        e.Handled = true; // чтобы Tab, стрелки и пробел не переключали меню

        var code = CodeOf(e);
        _down.Add(code);
        Register(code);
        _lastText = e.Key.ToString() == code ? code : $"{code}  ({e.Key})";
        UpdateTexts();
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        var code = CodeOf(e);
        _down.Remove(code);
        // Print Screen Windows присылает только при отпускании.
        Register(code);
    }

    private void OnDeactivated(object? sender, EventArgs e) => ReleaseAll();

    private void ReleaseAll()
    {
        var codes = _down.ToList();
        _down.Clear();
        foreach (var c in codes) Paint(c);
    }

    private void Register(string code)
    {
        if (code is "None" or "") return;
        if (_keys.ContainsKey(code))
        {
            _tested.Add(code);
            Paint(code);
            UpdateTexts();
        }
        else if (_extra.Add(code))
        {
            _extraPanel.Children.Add(new Border
            {
                Background = DoneBg,
                BorderBrush = DoneBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 4),
                Margin = new Thickness(0, 0, 8, 8),
                Child = new TextBlock { Text = code, FontSize = 12, Foreground = DoneText },
            });
            _extraRow.IsVisible = true;
        }
    }

    private void Paint(string code)
    {
        if (!_keys.TryGetValue(code, out var key)) return;
        var label = (TextBlock)key.Child!;
        if (_down.Contains(code))
        {
            key.Background = DownBg; key.BorderBrush = DownBg; label.Foreground = DownText;
        }
        else if (_tested.Contains(code))
        {
            key.Background = DoneBg; key.BorderBrush = DoneBorder; label.Foreground = DoneText;
        }
        else
        {
            key.Background = IdleBg; key.BorderBrush = IdleBorder; label.Foreground = IdleText;
        }
    }

    private void Reset()
    {
        _tested.Clear();
        _down.Clear();
        _extra.Clear();
        _extraPanel.Children.Clear();
        _extraRow.IsVisible = false;
        _lastText = "";
        foreach (var code in _keys.Keys) Paint(code);
        UpdateTexts();
    }

    private void UpdateTexts()
    {
        _counter.Text = string.Format(Loc.T("KeysTestedFmt"), _tested.Count, _keys.Count);
        _last.Text = _lastText.Length > 0 ? $"{Loc.T("LastKey")}: {_lastText}" : "";
    }

    private static Control LegendItem(IBrush bg, IBrush border, string key)
    {
        var text = Ui.Text(key, 12, Palette.Muted);
        text.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(4),
                    Background = bg, BorderBrush = border, BorderThickness = new Thickness(1),
                },
                text,
            },
        };
    }

    // ---------- Раскладка (полноразмерная ANSI, 104 клавиши) ----------

    private static List<KeyDef> Layout()
    {
        var keys = new List<KeyDef>();

        // Ряд клавиш с автоматическим X. Элемент с пустым Code — промежуток.
        void Row(double y, double x, params (string Code, string Label, double W)[] items)
        {
            foreach (var (code, label, w) in items)
            {
                if (code.Length > 0) keys.Add(new KeyDef(code, label, x, y, w));
                x += w;
            }
        }

        (string, string, double) K(string code, string label, double w = 1) => (code, label, w);
        (string, string, double) Gap(double w) => ("", "", w);

        // Функциональный ряд
        Row(0, 0,
            K("Escape", "Esc"), Gap(1),
            K("F1", "F1"), K("F2", "F2"), K("F3", "F3"), K("F4", "F4"), Gap(0.5),
            K("F5", "F5"), K("F6", "F6"), K("F7", "F7"), K("F8", "F8"), Gap(0.5),
            K("F9", "F9"), K("F10", "F10"), K("F11", "F11"), K("F12", "F12"), Gap(0.25),
            K("PrintScreen", "PrtSc"), K("ScrollLock", "ScrLk"), K("Pause", "Pause"));

        const double r1 = 1.25, r2 = 2.25, r3 = 3.25, r4 = 4.25, r5 = 5.25;

        Row(r1, 0,
            K("Backquote", "`"), K("Digit1", "1"), K("Digit2", "2"), K("Digit3", "3"), K("Digit4", "4"),
            K("Digit5", "5"), K("Digit6", "6"), K("Digit7", "7"), K("Digit8", "8"), K("Digit9", "9"),
            K("Digit0", "0"), K("Minus", "-"), K("Equal", "="), K("Backspace", "Backspace", 2), Gap(0.25),
            K("Insert", "Ins"), K("Home", "Home"), K("PageUp", "PgUp"), Gap(0.25),
            K("NumLock", "Num"), K("NumPadDivide", "/"), K("NumPadMultiply", "*"), K("NumPadSubtract", "-"));

        Row(r2, 0,
            K("Tab", "Tab", 1.5), K("Q", "Q"), K("W", "W"), K("E", "E"), K("R", "R"), K("T", "T"),
            K("Y", "Y"), K("U", "U"), K("I", "I"), K("O", "O"), K("P", "P"),
            K("BracketLeft", "["), K("BracketRight", "]"), K("Backslash", "\\", 1.5), Gap(0.25),
            K("Delete", "Del"), K("End", "End"), K("PageDown", "PgDn"), Gap(0.25),
            K("NumPad7", "7"), K("NumPad8", "8"), K("NumPad9", "9"));

        Row(r3, 0,
            K("CapsLock", "Caps", 1.75), K("A", "A"), K("S", "S"), K("D", "D"), K("F", "F"), K("G", "G"),
            K("H", "H"), K("J", "J"), K("K", "K"), K("L", "L"), K("Semicolon", ";"), K("Quote", "'"),
            K("Enter", "Enter", 2.25), Gap(3.5),
            K("NumPad4", "4"), K("NumPad5", "5"), K("NumPad6", "6"));

        Row(r4, 0,
            K("ShiftLeft", "Shift", 2.25), K("Z", "Z"), K("X", "X"), K("C", "C"), K("V", "V"), K("B", "B"),
            K("N", "N"), K("M", "M"), K("Comma", ","), K("Period", "."), K("Slash", "/"),
            K("ShiftRight", "Shift", 2.75), Gap(1.25), K("ArrowUp", "↑"), Gap(1.25),
            K("NumPad1", "1"), K("NumPad2", "2"), K("NumPad3", "3"));

        Row(r5, 0,
            K("ControlLeft", "Ctrl", 1.25), K("MetaLeft", "Win", 1.25), K("AltLeft", "Alt", 1.25),
            K("Space", "", 6.25),
            K("AltRight", "Alt", 1.25), K("MetaRight", "Win", 1.25), K("ContextMenu", "Menu", 1.25),
            K("ControlRight", "Ctrl", 1.25), Gap(0.25),
            K("ArrowLeft", "←"), K("ArrowDown", "↓"), K("ArrowRight", "→"), Gap(0.25),
            K("NumPad0", "0", 2), K("NumPadDecimal", "."));

        // Высокие клавиши цифрового блока
        keys.Add(new KeyDef("NumPadAdd", "+", 21.5, r2, 1, 2));
        keys.Add(new KeyDef("NumPadEnter", "Enter", 21.5, r4, 1, 2));
        return keys;
    }

    private static List<KeyDef> MacLayout()
    {
        var keys = new List<KeyDef>();
        void Row(double y, params (string Code, string Label, double W)[] items)
        {
            double x = 0;
            foreach (var (code, label, w) in items)
            {
                if (code.Length > 0) keys.Add(new KeyDef(code, label, x, y, w));
                x += w;
            }
        }
        (string, string, double) K(string code, string label, double w = 1) => (code, label, w);

        Row(0, K("Escape", "esc", 1.5), K("F1", "F1"), K("F2", "F2"), K("F3", "F3"), K("F4", "F4"), K("F5", "F5"), K("F6", "F6"),
            K("F7", "F7"), K("F8", "F8"), K("F9", "F9"), K("F10", "F10"), K("F11", "F11"), K("F12", "F12"));
        const double r1 = 1.25, r2 = 2.25, r3 = 3.25, r4 = 4.25, r5 = 5.25;
        Row(r1, K("Backquote", "`"), K("Digit1", "1"), K("Digit2", "2"), K("Digit3", "3"), K("Digit4", "4"), K("Digit5", "5"),
            K("Digit6", "6"), K("Digit7", "7"), K("Digit8", "8"), K("Digit9", "9"), K("Digit0", "0"), K("Minus", "-"), K("Equal", "="),
            K("Backspace", "delete", 2));
        Row(r2, K("Tab", "tab", 1.5), K("Q", "Q"), K("W", "W"), K("E", "E"), K("R", "R"), K("T", "T"), K("Y", "Y"), K("U", "U"),
            K("I", "I"), K("O", "O"), K("P", "P"), K("BracketLeft", "["), K("BracketRight", "]"), K("Backslash", "\\", 1.5));
        Row(r3, K("CapsLock", "caps", 1.75), K("A", "A"), K("S", "S"), K("D", "D"), K("F", "F"), K("G", "G"), K("H", "H"), K("J", "J"),
            K("K", "K"), K("L", "L"), K("Semicolon", ";"), K("Quote", "'"), K("Enter", "return", 2.25));
        Row(r4, K("ShiftLeft", "shift", 2.25), K("Z", "Z"), K("X", "X"), K("C", "C"), K("V", "V"), K("B", "B"), K("N", "N"), K("M", "M"),
            K("Comma", ","), K("Period", "."), K("Slash", "/"), K("ShiftRight", "shift", 2.75));
        Row(r5, ("", "", 1), K("ControlLeft", "⌃ control", 1.25), K("AltLeft", "⌥ option", 1.25), K("MetaLeft", "⌘", 1.5),
            K("Space", "", 5), K("MetaRight", "⌘", 1.5), K("AltRight", "⌥", 1.25), K("ArrowLeft", "←"));
        // Стрелки вверх/вниз — половинной высоты, как на MacBook
        keys.Add(new KeyDef("ArrowUp", "↑", 13, r5, 1, 0.5));
        keys.Add(new KeyDef("ArrowDown", "↓", 13, r5 + 0.5, 1, 0.5));
        keys.Add(new KeyDef("ArrowRight", "→", 14, r5, 1));
        return keys;
    }
}
