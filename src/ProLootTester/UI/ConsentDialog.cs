using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ProLootTester.Localization;

namespace ProLootTester.UI;

/// <summary>
/// Явное согласие на публикацию: показывает, что именно уйдёт на сайт,
/// и пропускает отправку только при отмеченной галочке.
/// </summary>
public sealed class ConsentDialog : Window
{
    private bool _accepted;

    private ConsentDialog(string payload)
    {
        Title = Loc.T("ConsentTitle");
        Width = 640;
        Height = 620;
        CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#141415"));
        Foreground = Palette.Text;

        var summary = new StackPanel { Spacing = 8 };
        foreach (var (label, value) in Summary(payload))
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*") };
            var l = new TextBlock { Text = label, Foreground = Palette.Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            var v = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(v, 1);
            grid.Children.Add(l);
            grid.Children.Add(v);
            summary.Children.Add(grid);
        }

        var json = new TextBox
        {
            Text = Pretty(payload),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"),
            FontSize = 11,
            Height = 220,
        };
        var details = new Expander
        {
            Header = Loc.T("ConsentShowJson"),
            Content = json,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var agree = new CheckBox { Content = new TextBlock { Text = Loc.T("ConsentCheckbox"), TextWrapping = TextWrapping.Wrap } };
        var send = Ui.MakeButton("ConsentSend", "", "accent");
        send.IsEnabled = false;
        agree.IsCheckedChanged += (_, _) => send.IsEnabled = agree.IsChecked == true;
        send.Click += (_, _) =>
        {
            _accepted = agree.IsChecked == true;
            Close();
        };
        var cancel = Ui.MakeButton("ConsentCancel", "", "ghost");
        cancel.Click += (_, _) => Close();

        var title = new TextBlock { Text = Loc.T("ConsentTitle"), FontSize = 20, FontWeight = FontWeight.Medium };
        var intro = new TextBlock { Text = Loc.T("ConsentIntro"), FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap };
        var never = new TextBlock { Text = Loc.T("ConsentNever"), FontSize = 12, Foreground = Palette.Dim, TextWrapping = TextWrapping.Wrap };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, send },
        };

        Content = new DockPanel
        {
            Margin = new Thickness(24),
            Children =
            {
                Docked(buttons, Dock.Bottom),
                Docked(agree, Dock.Bottom, new Thickness(0, 12, 0, 12)),
                new ScrollViewer
                {
                    Content = new StackPanel
                    {
                        Spacing = 12,
                        Children = { title, intro, Ui.Card(summary), never, details },
                    },
                },
            },
        };
    }

    private static Control Docked(Control c, Dock dock, Thickness? margin = null)
    {
        DockPanel.SetDock(c, dock);
        if (margin is Thickness m) c.Margin = m;
        return c;
    }

    /// <summary>Показать окно; true — пользователь согласился.</summary>
    public static async Task<bool> AskAsync(Window owner, string payload)
    {
        var dialog = new ConsentDialog(payload);
        await dialog.ShowDialog(owner);
        return dialog._accepted;
    }

    private static string Pretty(string payload)
    {
        try { return JsonNode.Parse(payload)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }); }
        catch { return payload; }
    }

    private static IEnumerable<(string, string)> Summary(string payload)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(payload); }
        catch { yield break; }
        if (root == null) yield break;

        string S(JsonNode? n) => n == null ? "—" : n.ToString();
        var system = root["system"];
        yield return (Loc.T("SecOs"), S(system?["os"]?["name"]));
        yield return (Loc.T("SecCpu"), S(system?["cpu"]?["name"]));
        var gpus = system?["gpus"]?.AsArray().Select(g => S(g?["name"])) ?? [];
        yield return (Loc.T("SecGpu"), string.Join(", ", gpus));
        var mem = system?["memory"];
        yield return (Loc.T("SecRam"), $"{S(mem?["total_gb"])} {Loc.T("UnitGB")} {S(mem?["type"])}".Replace("—", "").Trim());
        var disks = system?["storage"]?.AsArray().Select(d => S(d?["model"])) ?? [];
        yield return (Loc.T("SecDisks"), string.Join(", ", disks));
        var cpu = root["results"]?["cpu"];
        yield return (Loc.T("TileCpuSingle"), S(cpu?["single"]));
        yield return (Loc.T("TileCpuMulti"), S(cpu?["multi"]));
    }
}
