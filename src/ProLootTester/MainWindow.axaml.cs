using System.Reflection;
using Avalonia.Controls;
using Avalonia.Layout;
using ProLootTester.Localization;
using ProLootTester.Pages;
using ProLootTester.Services;
using ProLootTester.UI;

namespace ProLootTester;

public partial class MainWindow : Window
{
    private sealed record PageDef(string Key, string Glyph, Func<Control> Create, string Group, string[]? Tests = null);

    private readonly Dictionary<string, Control> _pages = [];
    private readonly List<Button> _langButtons = [];

    public MainWindow()
    {
        InitializeComponent();

        Loc.Bind(TaglineText, "AppTagline");
        Loc.Bind(LanguageLabel, "Language");
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version?.ToString(3);

        // Порядок разделов прежний; группы — сведения, ручные проверки, нагрузка, отчёт
        PageDef[] defs =
        [
            new("NavSystem", Glyphs.System, () => new SystemPage(), "NavGroupInfo"),
            new("NavSensors", Glyphs.Sensors, () => new SensorsPage(), "NavGroupInfo"),
            new("NavStorage", Glyphs.Storage, () => new StoragePage(), "NavGroupInfo"),
            new("NavDisplay", Glyphs.Display, () => new DisplayPage(), "NavGroupChecks", ["display.colors", "display.gradients", "display.motion"]),
            new("NavKeyboard", Glyphs.Keyboard, () => new KeyboardPage(), "NavGroupChecks", ["keyboard"]),
            new("NavMouse", Glyphs.Mouse, () => new MousePage(), "NavGroupChecks", ["mouse", "touchpad"]),
            new("NavTouch", Glyphs.Touch, () => new TouchPage(), "NavGroupChecks", ["touchscreen", "pen"]),
            new("NavGamepad", Glyphs.Gamepad, () => new GamepadPage(), "NavGroupChecks", ["gamepad"]),
            new("NavAudio", Glyphs.Audio, () => AudioEngine.Supported
                ? new AudioPage() : new PlaceholderPage("NavAudio", Glyphs.Audio, "OnlyWindowsText", "OnlyWindowsTitle"), "NavGroupChecks", ["audio.speakers", "audio.mic"]),
            new("NavCameras", Glyphs.Camera, () => OperatingSystem.IsMacOS() ? new MacCameraPage() : new CameraPage(), "NavGroupChecks", ["cameras"]),
            new("NavPerformance", "\uEC4A", () => new PerformancePage(), "NavGroupLoad"),
            new("NavGame3D", "\uE7F4", () => new GameBenchPage(), "NavGroupLoad"),
            new("NavStress", Glyphs.Stress, () => new StressPage(), "NavGroupLoad"),
            new("NavBattery", Glyphs.Battery, () => new BatteryPage(), "NavGroupLoad"),
            new("NavReport", Glyphs.Report, () => new ReportPage(), "NavGroupReport"),
        ];

        RadioButton? first = null;
        string? group = null;
        foreach (var def in defs)
        {
            if (def.Group != group)
            {
                // Подпись группы ближе к своим пунктам, чем к предыдущей группе
                var header = new TextBlock { FontSize = 12, Margin = new Avalonia.Thickness(12, group == null ? 0 : 12, 0, 4) };
                Loc.Bind(header, def.Group);
                header.Foreground = UI.Palette.Dim;
                NavPanel.Children.Add(header);
                group = def.Group;
            }

            var label = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            Loc.Bind(label, def.Key);
            label.ClearValue(TextBlock.ForegroundProperty);
            label.Margin = new Avalonia.Thickness(12, 0, 0, 0);
            Grid.SetColumn(label, 1);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            row.Children.Add(Ui.Icon(def.Glyph, 16));
            row.Children.Add(label);
            if (def.Tests != null)
            {
                // Фирменная деталь: индикатор «годен / брак», как светодиод на стенде
                var led = new Avalonia.Controls.Shapes.Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
                Grid.SetColumn(led, 2);
                row.Children.Add(led);
                var tests = def.Tests;
                void SyncLed()
                {
                    var outcomes = tests.Select(TestResults.Get).ToList();
                    bool bad = outcomes.Contains(TestOutcome.Failed);
                    bool good = outcomes.Contains(TestOutcome.Passed);
                    led.IsVisible = bad || good;
                    led.Fill = new Avalonia.Media.SolidColorBrush(bad ? UI.Palette.BadColor : UI.Palette.GoodColor);
                }
                TestResults.Changed += SyncLed;
                SyncLed();
            }

            var item = new RadioButton { GroupName = "nav", Content = row };
            item.Classes.Add("nav");
            item.IsCheckedChanged += (_, _) =>
            {
                if (item.IsChecked == true) Show(def);
            };
            NavPanel.Children.Add(item);
            first ??= item;
        }

        // Ссылки на сайт и группу
        foreach (var (glyph, text, url) in new[]
                 {
                     ("\uE774", "pro-loot.store", "https://pro-loot.store/"),
                     ("\uE8BD", "vk.ru/proloot", "https://vk.ru/proloot"),
                 })
        {
            // Только значок: подпись — во всплывающей подсказке, чтобы меню помещалось без прокрутки
            var link = new Button { Content = Ui.Icon(glyph, 16), Width = 32, Height = 32, Padding = new Avalonia.Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center };
            link.Classes.Add("link");
            ToolTip.SetTip(link, text);
            link.Click += (_, _) => Services.SensorService.OpenUrl(url);
            LinksPanel.Children.Add(link);
        }

        foreach (var (code, text) in Loc.Languages)
        {
            var b = new Button { Content = text };
            b.Classes.Add("lang");
            b.Click += (_, _) =>
            {
                Loc.Set(code);
                UpdateLanguageButtons();

        // Тема: как в системе, светлая, тёмная
        var themeButtons = new List<Button>();
        foreach (var (mode, glyph, key) in new[] { (ThemeMode.System, "\uF102", "ThemeSystem"), (ThemeMode.Light, "\uE706", "ThemeLight"), (ThemeMode.Dark, "\uF101", "ThemeDark") })
        {
            var b = new Button { Content = Ui.Icon(glyph, 16), Tag = mode };
            b.Classes.Add("theme");
            ToolTip.SetTip(b, Loc.T(key));
            Loc.Changed += () => ToolTip.SetTip(b, Loc.T(key));
            b.Click += (_, _) => UI.Theme.Set(mode);
            themeButtons.Add(b);
            ThemePanel.Children.Add(b);
        }
        void SyncTheme()
        {
            foreach (var b in themeButtons) Ui.SetClass(b, "active", (ThemeMode)b.Tag! == UI.Theme.Mode);
        }
        SyncTheme();
        UI.Theme.Changed += () =>
        {
            SyncTheme();
            UI.Theme.ApplyCaption(this);
            // Страницы не пересоздаём (идущий тест не прервётся): кисти палитры перекрашиваются на месте
            if (PageHost.Content is Control page) page.InvalidateVisual();
        };
        Opened += (_, _) => UI.Theme.ApplyCaption(this);
            };
            b.Tag = code;
            _langButtons.Add(b);
            LanguagePanel.Children.Add(b);
        }
        UpdateLanguageButtons();

        if (first != null) first.IsChecked = true;
        if (Environment.GetEnvironmentVariable("PROLOOT_SELFTEST") == "1") SelfTest();
    }

    /// <summary>Самопроверка для сборки: по очереди открывает все разделы и языки, ошибки пишет в журнал сбоев.</summary>
    private void SelfTest()
    {
        var items = NavPanel.Children.OfType<RadioButton>().ToList();
        var langs = Loc.Languages.Select(l => l.Code).ToList();
        int step = 0;
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (step < items.Count)
                {
                    Console.WriteLine($"SELFTEST page {step + 1}/{items.Count}");
                    items[step].IsChecked = true;
                }
                else if (step < items.Count + langs.Count)
                {
                    var code = langs[step - items.Count];
                    Console.WriteLine($"SELFTEST lang {code}");
                    Loc.Set(code);
                }
                else
                {
                    timer.Stop();
                    Console.WriteLine("SELFTEST DONE");
                    Close();
                }
            }
            catch (Exception ex) { Program.Log("selftest", ex); }
            step++;
        };
        timer.Start();
    }

    /// <summary>Пункты меню — для снимков разделов (<see cref="Screens"/>).</summary>
    internal List<RadioButton> NavItems => NavPanel.Children.OfType<RadioButton>().ToList();

    private PageDef? _current;

    private void Show(PageDef def)
    {
        _current = def;
        if (!_pages.TryGetValue(def.Key, out var page))
        {
            page = def.Create();
            _pages[def.Key] = page;
        }
        PageHost.Content = page;
    }

    private void UpdateLanguageButtons()
    {
        foreach (var b in _langButtons)
        {
            var active = (string?)b.Tag == Loc.Lang;
            if (active && !b.Classes.Contains("active")) b.Classes.Add("active");
            if (!active) b.Classes.Remove("active");
        }
    }
}
