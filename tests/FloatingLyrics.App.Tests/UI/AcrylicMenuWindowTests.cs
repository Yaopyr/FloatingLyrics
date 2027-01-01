using System.Linq;
using System.Windows.Controls;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Tests.Settings;
using FloatingLyrics.App.UI;

namespace FloatingLyrics.App.Tests.UI;

/// <summary>
/// Pins the shared acrylic menu's visual seam: checked items render a leading
/// checkmark glyph, unchecked items render none, and separators are untouched.
/// </summary>
public sealed class AcrylicMenuWindowTests
{
    private const string CheckmarkGlyph = "✓";

    [StaFact]
    public void CheckedItem_RendersCheckmark_UncheckedItemDoesNot() => WpfTestHost.Run(() =>
    {
        var items = new[]
        {
            new AppMenuItem("已勾选项", null, IsChecked: true),
            new AppMenuItem("未勾选项", null),
            AppMenuItem.Separator,
        };

        var window = new AcrylicMenuWindow(items);
        try
        {
            window.UpdateLayout();

            var host = (StackPanel)window.FindName("ItemsHost");
            var rows = host.Children.OfType<Border>()
                .Where(b => b.Child is DockPanel)
                .ToList();

            Assert.Equal(2, rows.Count);

            Assert.Equal(CheckmarkGlyph, GetCheckmark(rows[0]).Text);
            Assert.Equal("已勾选项", GetLabel(rows[0]).Text);

            Assert.Equal(string.Empty, GetCheckmark(rows[1]).Text);
            Assert.Equal("未勾选项", GetLabel(rows[1]).Text);
        }
        finally
        {
            window.Close();
        }
    });

    private static TextBlock GetCheckmark(Border row) =>
        (TextBlock)((DockPanel)row.Child).Children[0];

    private static TextBlock GetLabel(Border row) =>
        (TextBlock)((DockPanel)row.Child).Children[1];
}
