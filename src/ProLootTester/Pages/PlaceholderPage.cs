using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ProLootTester.UI;

namespace ProLootTester.Pages;

/// <summary>Заглушка для разделов, которые появятся в следующих версиях.</summary>
public sealed class PlaceholderPage : UserControl
{
    public PlaceholderPage(string titleKey, string glyph, string textKey = "ComingSoonText", string headKey = "ComingSoonTitle")
    {
        var logo = new Image
        {
            Width = 96,
            Height = 96,
            Opacity = 0.9,
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://ProLootTester/Assets/logo.png"))),
        };

        var body = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                logo,
                Ui.Text(headKey, 20, weight: FontWeight.SemiBold),
                Ui.Text(textKey, 14, Palette.Muted),
            },
        };
        foreach (var c in body.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)body.Children[2]).TextAlignment = TextAlignment.Center;
        ((TextBlock)body.Children[2]).MaxWidth = 420;

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { Ui.IconBadge(glyph, 44), Ui.PageTitle(titleKey, null) },
        };

        var card = Ui.Card(body);
        card.Padding = new Thickness(40, 48);
        card.Margin = new Thickness(0, 28, 0, 0);

        Content = new StackPanel
        {
            Margin = new Thickness(36, 30),
            Children = { header, card },
        };
    }
}
