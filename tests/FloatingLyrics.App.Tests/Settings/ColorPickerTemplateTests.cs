using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingLyrics.App.Settings.Controls;
using HandyControl.Interactivity;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Exercises the real HandyControl <c>ColorPicker</c> template behind the
/// popup: the derived picker must resolve the base type's implicit style, the
/// opaque-only template parts must be hidden, and the footer must be localized.
/// The App merges the HandyControl theme in App.xaml; this test merges it for
/// the duration of the body because the popup's visual tree is not parented to
/// the window that owns the placement target.
/// </summary>
public class ColorPickerTemplateTests
{
    private static readonly FieldInfo PickerField = typeof(ColorPickerPopup)
        .GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic)!;

    [StaFact]
    public void Open_AppliesTheTemplate_HidesAlphaControls_AndLocalizesTheFooter() => WpfTestHost.Run(() =>
    {
        var mergedTheme = MergeHandyControlTheme();
        var button = new Button();
        var window = new Window
        {
            Content = button,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false,
            ShowActivated = false,
            Left = -20000,
            Top = -20000,
        };

        using var popup = new ColorPickerPopup();
        window.Show();
        try
        {
            popup.Open(Colors.Red, button);
            PumpDispatcher(window.Dispatcher);

            var picker = Assert.IsAssignableFrom<HandyControl.Controls.ColorPicker>(PickerField.GetValue(popup));

            // A derived type gets no implicit style of its own; the popup sets
            // the base type's style explicitly, so this guards that fix.
            Assert.NotNull(picker.Style);
            var template = picker.Template;
            Assert.NotNull(template);

            var opacitySlider = Assert.IsAssignableFrom<UIElement>(
                template!.FindName("PART_SliderOpacity", picker));
            Assert.Equal(Visibility.Collapsed, opacitySlider.Visibility);

            var rgbPanel = Assert.IsAssignableFrom<Panel>(template.FindName("PART_PanelRgb", picker));
            Assert.True(rgbPanel.Children.Count >= 4);
            Assert.Equal(Visibility.Collapsed, Assert.IsAssignableFrom<UIElement>(rgbPanel.Children[3]).Visibility);

            Assert.Equal("取消", ButtonContentFor(picker, ControlCommands.Cancel));
            Assert.Equal("确定", ButtonContentFor(picker, ControlCommands.Confirm));
        }
        finally
        {
            popup.Close();
            window.Close();
            PumpDispatcher(window.Dispatcher);
            RemoveHandyControlTheme(mergedTheme);
        }
    });

    private static ResourceDictionary? MergeHandyControlTheme()
    {
        var application = Application.Current
            ?? throw new InvalidOperationException("ColorPickerTemplateTests must run through WpfTestHost.");
        var dictionaries = application.Resources.MergedDictionaries;
        if (dictionaries.OfType<HandyControl.Themes.Theme>().Any())
        {
            return null;
        }

        var theme = new HandyControl.Themes.Theme();
        dictionaries.Add(theme);
        return theme;
    }

    private static void RemoveHandyControlTheme(ResourceDictionary? theme)
    {
        if (theme is not null)
        {
            Application.Current.Resources.MergedDictionaries.Remove(theme);
        }
    }

    private static string? ButtonContentFor(DependencyObject root, RoutedCommand command)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is Button { Command: { } buttonCommand } button
                && ReferenceEquals(buttonCommand, command))
            {
                return button.Content as string;
            }

            if (ButtonContentFor(child, command) is { } content)
            {
                return content;
            }
        }

        return null;
    }

    private static void PumpDispatcher(Dispatcher dispatcher) =>
        dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
