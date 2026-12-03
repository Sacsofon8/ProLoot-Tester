using System.Reflection;
using Avalonia.Controls;
using Avalonia.Layout;
using ProLootTester.Localization;
using ProLootTester.Pages;
using ProLootTester.UI;

namespace ProLootTester;

public partial class MainWindow : Window
{
    private sealed record PageDef(string Key, string Glyph, Func<Control> Create);

    private readonly Dictionary<string, Control> _pages = [];
    private readonly List<Button> _langButtons = [];

    public MainWindow()
    {
        InitializeComponent();

        Loc.Bind(TaglineText, "AppTagline");
        Loc.Bind(LanguageLabel, "Language");
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"ProLoot Tester v{version?.ToString(3)}";

        PageDef[] defs =
        [
            new("NavSystem", Glyphs.System, () => new SystemPage()),
            new("NavSensors", Glyphs.Sensors, () => new PlaceholderPage("NavSensors", Glyphs.Sensors)),
            new("NavStorage", Glyphs.Storage, () => new PlaceholderPage("NavStorage", Glyphs.Storage)),
            new("NavDisplay", Glyphs.Display, () => new PlaceholderPage("NavDisplay", Glyphs.Display)),
            new("NavKeyboard", Glyphs.Keyboard, () => new PlaceholderPage("NavKeyboard", Glyphs.Keyboard)),
            new("NavAudio", Glyphs.Audio, () => new PlaceholderPage("NavAudio", Glyphs.Audio)),
            new("NavCameras", Glyphs.Camera, () => new PlaceholderPage("NavCameras", Glyphs.Camera)),
            new("NavStress", Glyphs.Stress, () => new PlaceholderPage("NavStress", Glyphs.Stress)),
            new("NavReport", Glyphs.Report, () => new PlaceholderPage("NavReport", Glyphs.Report)),
        ];

        RadioButton? first = null;
        foreach (var def in defs)
        {
            var label = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            Loc.Bind(label, def.Key);
            label.ClearValue(TextBlock.ForegroundProperty);

            var item = new RadioButton
            {
                GroupName = "nav",
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children = { Ui.Icon(def.Glyph, 16), label },
                },
            };
            item.Classes.Add("nav");
            item.IsCheckedChanged += (_, _) =>
            {
                if (item.IsChecked == true) Show(def);
            };
            NavPanel.Children.Add(item);
            first ??= item;
        }

        foreach (var (code, text) in Loc.Languages)
        {
            var b = new Button { Content = text };
            b.Classes.Add("lang");
            b.Click += (_, _) =>
            {
                Loc.Set(code);
                UpdateLanguageButtons();
            };
            b.Tag = code;
            _langButtons.Add(b);
            LanguagePanel.Children.Add(b);
        }
        UpdateLanguageButtons();

        if (first != null) first.IsChecked = true;
    }

    private void Show(PageDef def)
    {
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
