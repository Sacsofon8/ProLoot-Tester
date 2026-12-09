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
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Ui.IconBadge(glyph, 44), Ui.PageTitle(titleKey, null) },
        };

        var card = Ui.EmptyState(glyph, headKey, textKey);
        card.Margin = new Thickness(0, 24, 0, 0);

        Content = new StackPanel
        {
            Margin = new Thickness(32),
            Children = { header, card },
        };
    }
}
