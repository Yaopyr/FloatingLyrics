using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingLyrics.App.Settings.Theme;
using HandyControl.Controls;
using HandyControl.Data;
using HandyControl.Interactivity;
using Color = System.Windows.Media.Color;
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// A reusable visual colour picker in a <see cref="Popup"/>, backed by
/// HandyControl's <see cref="ColorPicker"/>. The picker is created on first
/// <see cref="Open"/> so panels and tests never load its template up front.
/// Colours are opaque-only: the opacity slider and alpha input are hidden and
/// every committed colour is stripped to #RRGGBB.
/// </summary>
internal sealed class ColorPickerPopup : IDisposable
{
    private Popup? _popup;
    private SettingsColorPicker? _picker;
    private bool _syncing;
    private bool _suppressClosed;

    /// <summary>Raised with an opaque colour when the user confirms.</summary>
    public event EventHandler<Color>? Confirmed;

    /// <summary>Raised when the user cancels or clicks outside the popup.</summary>
    public event EventHandler? Canceled;

    /// <summary>Shows the picker below <paramref name="target"/>, seeded with <paramref name="current"/>.</summary>
    public void Open(Color current, FrameworkElement target)
    {
        ArgumentNullException.ThrowIfNull(target);
        EnsureCreated();
        _suppressClosed = false;

        _syncing = true;
        try
        {
            _picker!.SelectedBrush = new SolidColorBrush(ToOpaque(current));
        }
        finally
        {
            _syncing = false;
        }

        _popup!.PlacementTarget = target;
        _popup.IsOpen = true;
    }

    /// <summary>Closes the popup without raising <see cref="Canceled"/>.</summary>
    public void Close()
    {
        if (_popup is null || !_popup.IsOpen)
        {
            return;
        }

        // Popup raises Closed later (its Fade animation destroys the window on a
        // dispatcher timer), so the flag has to survive until Closed arrives.
        _suppressClosed = true;
        _popup.IsOpen = false;
    }

    public void Dispose()
    {
        if (_picker is not null)
        {
            _picker.SelectedColorChanged -= OnSelectedColorChanged;
            _picker.Confirmed -= OnPickerConfirmed;
            _picker.Canceled -= OnPickerCanceled;
            _picker = null;
        }

        if (_popup is not null)
        {
            _popup.Closed -= OnPopupClosed;
            Close();
            _popup.Child = null;
            _popup = null;
        }
    }

    /// <summary>Drops the alpha channel; configuration only stores #RRGGBB.</summary>
    internal static Color ToOpaque(Color color) => Color.FromRgb(color.R, color.G, color.B);

    private void EnsureCreated()
    {
        if (_popup is not null)
        {
            return;
        }

        _picker = new SettingsColorPicker();

        // Implicit styles key on the exact control type, so the derived picker
        // must reference HandyControl's ColorPicker style explicitly or it has
        // no template at all.
        _picker.SetResourceReference(FrameworkElement.StyleProperty, typeof(ColorPicker));
        _picker.SelectedColorChanged += OnSelectedColorChanged;
        _picker.Confirmed += OnPickerConfirmed;
        _picker.Canceled += OnPickerCanceled;

        var header = new TextBlock
        {
            Text = "颜色按 #RRGGBB 保存",
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 6),
        };
        header.SetResourceReference(TextBlock.ForegroundProperty, ThemeTokens.ResourceKey("TextSecondary"));

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(_picker);

        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Child = content,
        };
        border.SetResourceReference(Border.BackgroundProperty, ThemeTokens.ResourceKey("PanelBackground"));
        border.SetResourceReference(Border.BorderBrushProperty, ThemeTokens.ResourceKey("Stroke"));

        _popup = new Popup
        {
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = PlaceBelowOrAbove,
            Child = border,
        };
        _popup.Closed += OnPopupClosed;
    }

    private static CustomPopupPlacement[] PlaceBelowOrAbove(Size popupSize, Size targetSize, Point offset) =>
    [
        new CustomPopupPlacement(new Point(0, targetSize.Height), PopupPrimaryAxis.Horizontal),
        new CustomPopupPlacement(new Point(0, -popupSize.Height), PopupPrimaryAxis.Horizontal),
    ];

    private void OnSelectedColorChanged(object? sender, FunctionEventArgs<Color> e)
    {
        if (_syncing || _picker is null || e.Info.A == 255)
        {
            return;
        }

        var color = e.Info;

        // Re-assigning SelectedBrush synchronously from its own change callback
        // re-enters HandyControl's DP callback and throws (Freezable context),
        // so coerce on the next dispatcher turn instead. Skip when a newer edit
        // already replaced the color.
        _picker.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_picker is null || _picker.SelectedBrush.Color != color)
            {
                return;
            }

            _syncing = true;
            try
            {
                _picker.SelectedBrush = new SolidColorBrush(ToOpaque(color));
            }
            finally
            {
                _syncing = false;
            }
        }));
    }

    private void OnPickerConfirmed(object? sender, FunctionEventArgs<Color> e)
    {
        if (_picker is null)
        {
            return;
        }

        var color = ToOpaque(_picker.SelectedBrush.Color);
        Close();
        Confirmed?.Invoke(this, color);
    }

    private void OnPickerCanceled(object? sender, EventArgs e)
    {
        Close();
        Canceled?.Invoke(this, EventArgs.Empty);
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        // A Close followed by a quick Open leaves this stale Closed queued; the
        // popup is already open again, so it belongs to the old session.
        if (_popup is { IsOpen: true })
        {
            return;
        }

        if (_suppressClosed)
        {
            _suppressClosed = false;
            return;
        }

        Canceled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// HandyControl's picker without the opacity controls. The template supplies
    /// the opacity slider and an RGB+A row; both are hidden here instead of
    /// duplicating the template.
    /// </summary>
    private sealed class SettingsColorPicker : ColorPicker
    {
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (GetTemplateChild("PART_SliderOpacity") is UIElement opacitySlider)
            {
                opacitySlider.Visibility = Visibility.Collapsed;
            }

            if (GetTemplateChild("PART_PanelRgb") is Panel rgbPanel
                && rgbPanel.Children.Count >= 4
                && rgbPanel.Children[3] is UIElement alphaInput)
            {
                alphaInput.Visibility = Visibility.Collapsed;
            }

            // HandyControls ships English-only neutral lang resources, so the
            // footer is localized here instead of via ConfigHelper.SetLang.
            SetButtonText(this, ControlCommands.Cancel, "取消");
            SetButtonText(this, ControlCommands.Confirm, "确定");
        }

        private static void SetButtonText(DependencyObject root, RoutedCommand command, string text)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is Button { Command: { } buttonCommand } button
                    && ReferenceEquals(buttonCommand, command))
                {
                    button.Content = text;
                    return;
                }

                SetButtonText(child, command, text);
            }
        }
    }
}
