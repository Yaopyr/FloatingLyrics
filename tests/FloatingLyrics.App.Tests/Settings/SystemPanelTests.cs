using System.Windows;
using FloatingLyrics.App.Settings.Panels;

namespace FloatingLyrics.App.Tests.Settings;

public class SystemPanelTests
{
    [StaFact]
    public void Layout_UsesCardStyleAndScrollGutter() => WpfTestHost.Run(() =>
    {
        var panel = new SystemPanel();

        Assert.Equal("系统", panel.SectionTitle);
        Assert.Equal(8, panel.RootGrid.Margin.Right);
        Assert.Equal(new Thickness(0, 0, 10, 0), panel.ScrollHost.Padding);
        Assert.IsType<Style>(panel.FindResource("GroupCardStyle"));
    });
}
