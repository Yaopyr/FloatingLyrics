using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using FloatingLyrics.App.Settings.Theme;
using FloatingLyrics.Core.Config;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using DragDropEffects = System.Windows.DragDropEffects;
using HcTextBox = HandyControl.Controls.TextBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MediaColors = System.Windows.Media.Colors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Rectangle = System.Windows.Shapes.Rectangle;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// The custom palette surface from design doc section 13: 20x20 rounded swatches,
/// a delete "x" on hover, click-to-expand editing (hex box plus the twelve
/// presets), a trailing dashed "+" block and drag-to-reorder. Every completed
/// gesture writes <c>Appearance.CustomPalette</c> once through
/// <see cref="SettingsSession.Update"/>; invalid hex never reaches the config.
/// </summary>
internal sealed partial class PaletteEditorView : UserControl, IDisposable
{
    private const string InvalidHexMessage = "请输入 #RRGGBB 格式的颜色值。";
    private const string DuplicateMessage = "该颜色已在色板中。";
    private const string PlaceholderHex = "#RRGGBB";

    private readonly PaletteEditor _editor = new();
    private readonly PaletteDragController _drag;
    private readonly ColorPickerPopup _picker;
    private SettingsSession? _session;
    private int _expandedIndex = -1;
    private bool _adding;
    private bool _rendering;
    private bool _disposed;

    // Popup interaction state. The picker takes keyboard focus, so focus loss
    // is ignored while it is open and the clicked row's controls are remembered
    // for the confirm/cancel callbacks.
    private bool _pickerOpen;
    private int? _pickerIndex;
    private HcTextBox? _pickerBox;
    private TextBlock? _pickerError;

    // The editor panel currently on screen; used to commit an in-flight edit
    // before another gesture (switching swatches, adding, deleting, dragging).
    private HcTextBox? _activeBox;
    private TextBlock? _activeError;
    private int? _activeIndex;

    public PaletteEditorView()
        : this(new PaletteDragController())
    {
    }

    internal PaletteEditorView(PaletteDragController drag)
    {
        _drag = drag ?? throw new ArgumentNullException(nameof(drag));
        InitializeComponent();

        _picker = new ColorPickerPopup();
        _picker.Confirmed += OnPickerConfirmed;
        _picker.Canceled += OnPickerCanceled;

        _drag.MoveRequested += OnDragMoveRequested;
        MouseMove += OnViewMouseMove;
        // Preview handlers run before the swatch's direct MouseLeftButtonUp
        // handler, which sets e.Handled = true after toggling the editor.
        PreviewMouseLeftButtonUp += OnViewPreviewMouseLeftButtonUp;
        PreviewMouseLeftButtonDown += OnViewPreviewMouseLeftButtonDown;
        Render();
    }

    internal IReadOnlyList<string> Colors => _editor.Colors;

    /// <summary>Drag state machine; exposed for the drag tests.</summary>
    internal PaletteDragController Drag => _drag;

    /// <summary>Binds the view to the session and shows the current palette.</summary>
    internal void Initialize(SettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        _session.Changed += OnSessionChanged;
        LoadFromConfig();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _picker.Confirmed -= OnPickerConfirmed;
        _picker.Canceled -= OnPickerCanceled;
        _picker.Dispose();

        if (_session is not null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }
    }

    /// <summary>Appends a colour and writes it once; invalid or duplicate values are ignored.</summary>
    internal bool TryAddColor(string hex)
    {
        if (_disposed || !_editor.CanAdd || !ColorHex.TryParse(hex, out var color))
        {
            return false;
        }

        var normalized = ColorHex.ToHex(color);
        if (IsDuplicate(-1, normalized))
        {
            return false;
        }

        var wasAdding = _adding;
        _adding = false;
        if (!_editor.TryAdd(normalized))
        {
            _adding = wasAdding;
            return false;
        }

        Render();
        WriteToSession();
        return true;
    }

    /// <summary>Replaces one colour and writes it once; invalid or duplicate values are ignored.</summary>
    internal bool TryUpdateColor(int index, string hex)
    {
        if (_disposed || index < 0 || index >= _editor.Colors.Count || !ColorHex.TryParse(hex, out var color))
        {
            return false;
        }

        var normalized = ColorHex.ToHex(color);
        if (IsDuplicate(index, normalized))
        {
            return false;
        }

        if (string.Equals(_editor.Colors[index], normalized, StringComparison.Ordinal))
        {
            return true;
        }

        if (!_editor.TryUpdate(index, normalized))
        {
            return false;
        }

        Render();
        WriteToSession();
        return true;
    }

    /// <summary>Focus loss only ends a draft when the picker is not the new focus owner.</summary>
    internal static bool ShouldHandleFocusLoss(bool pickerOpen) => !pickerOpen;

    /// <summary>Commits a colour chosen in the picker through the normal add/update path.</summary>
    internal bool ApplyPickedColor(int? index, Color color, TextBlock? error = null)
    {
        var hex = ColorHex.ToHex(color);
        var applied = index is int i ? TryUpdateColor(i, hex) : TryAddColor(hex);
        if (!applied && error is not null)
        {
            ShowError(error, DuplicateMessage);
        }

        return applied;
    }

    internal void DeleteColor(int index)
    {
        if (_disposed || index < 0 || index >= _editor.Colors.Count)
        {
            return;
        }

        CommitActiveEditor(revertInvalid: true);
        if (index >= _editor.Colors.Count)
        {
            return;
        }

        _editor.RemoveAt(index);
        if (_expandedIndex == index)
        {
            _expandedIndex = -1;
        }
        else if (_expandedIndex > index)
        {
            _expandedIndex--;
        }

        _adding = false;
        Render();
        WriteToSession();
    }

    internal void MoveColor(int fromIndex, int toIndex)
    {
        if (_disposed)
        {
            return;
        }

        CommitActiveEditor(revertInvalid: true);
        if (fromIndex < 0 || fromIndex >= _editor.Colors.Count
            || toIndex < 0 || toIndex >= _editor.Colors.Count
            || fromIndex == toIndex)
        {
            return;
        }

        _editor.Move(fromIndex, toIndex);
        _expandedIndex = -1;
        _adding = false;
        Render();
        WriteToSession();
    }

    private void OnSessionChanged(AppConfig config)
    {
        if (_disposed || _rendering)
        {
            return;
        }

        LoadFromConfig();
    }

    private void LoadFromConfig()
    {
        if (_disposed || _session is null)
        {
            return;
        }

        var colors = _session.Current.Appearance.CustomPalette;
        if (ColorsEqual(_editor.Colors, colors))
        {
            return;
        }

        _editor.Load(colors);
        _expandedIndex = -1;
        _adding = false;
        Render();
    }

    private void WriteToSession()
    {
        if (_session is null)
        {
            return;
        }

        var colors = _editor.Colors.ToArray();
        _session.Update(config => config.Appearance.CustomPalette = [.. colors]);
    }

    private void Render()
    {
        if (_disposed)
        {
            return;
        }

        ClosePicker();

        _rendering = true;
        try
        {
            SwatchPanel.Children.Clear();

            var colors = _editor.Colors;
            var empty = colors.Count == 0 && !_adding;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            SwatchPanel.Visibility = colors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            for (var i = 0; i < colors.Count; i++)
            {
                SwatchPanel.Children.Add(CreateSwatch(i, colors[i]));
            }

            // The empty state owns its own add button; the trailing dashed block
            // only appears once there is at least one swatch. At the cap it stays
            // visible but disabled, with the limit hint below.
            if (!_adding && colors.Count > 0)
            {
                SwatchPanel.Children.Add(CreateAddSwatch(_editor.CanAdd));
            }

            LimitHint.Visibility = _editor.CanAdd ? Visibility.Collapsed : Visibility.Visible;

            RenderExpanded();
        }
        finally
        {
            _rendering = false;
        }
    }

    private void RenderExpanded()
    {
        ClosePicker();

        ExpandedHost.Content = null;
        ExpandedHost.Visibility = Visibility.Collapsed;
        _activeBox = null;
        _activeError = null;
        _activeIndex = null;

        if (_adding)
        {
            ExpandedHost.Content = CreateColorEditor(null, null);
            ExpandedHost.Visibility = Visibility.Visible;
            return;
        }

        if (_expandedIndex >= 0 && _expandedIndex < _editor.Colors.Count)
        {
            ExpandedHost.Content = CreateColorEditor(_expandedIndex, _editor.Colors[_expandedIndex]);
            ExpandedHost.Visibility = Visibility.Visible;
        }
    }

    private FrameworkElement CreateSwatch(int index, string hex)
    {
        var swatch = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(3),
            Background = CreateBrush(ParseColor(hex)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = hex,
        };
        swatch.SetResourceReference(Border.BorderBrushProperty, ThemeTokens.ResourceKey("Stroke"));
        AutomationProperties.SetName(swatch, $"色板颜色 {hex}");
        swatch.MouseLeftButtonUp += (_, e) =>
        {
            if (_drag.ConsumeClickSuppression())
            {
                return;
            }

            ToggleExpanded(index);
            e.Handled = true;
        };
        swatch.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _drag.BeginTracking(swatch, index, e.GetPosition(this));
            }
        };

        var delete = new Button
        {
            Content = "×",
            Width = 12,
            Height = 12,
            FontSize = 10,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Opacity = 0.9,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Focusable = false,
            Visibility = Visibility.Collapsed,
            ToolTip = "删除",
        };
        delete.SetResourceReference(Button.BackgroundProperty, ThemeTokens.ResourceKey("PanelBackground"));
        delete.SetResourceReference(Button.ForegroundProperty, ThemeTokens.ResourceKey("TextPrimary"));
        AutomationProperties.SetName(delete, $"删除颜色 {hex}");
        delete.Click += (_, _) => DeleteColor(index);

        var host = new Grid
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(0, 0, 6, 6),
            Background = Brushes.Transparent,
        };
        host.Children.Add(swatch);
        host.Children.Add(delete);
        host.MouseEnter += (_, _) => delete.Visibility = Visibility.Visible;
        host.MouseLeave += (_, _) => delete.Visibility = Visibility.Collapsed;

        host.AllowDrop = true;
        host.DragOver += (_, e) =>
        {
            e.Effects = _drag.CanDrop ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        host.Drop += (_, e) =>
        {
            if (_drag.Drop(index, e.Data))
            {
                e.Handled = true;
            }
        };

        return host;
    }

    private FrameworkElement CreateAddSwatch(bool enabled)
    {
        var dashed = new Rectangle
        {
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 2, 2 },
            RadiusX = 3,
            RadiusY = 3,
        };
        dashed.SetResourceReference(Shape.StrokeProperty, ThemeTokens.ResourceKey("Stroke"));

        var plus = new TextBlock
        {
            Text = "+",
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        plus.SetResourceReference(TextBlock.ForegroundProperty, ThemeTokens.ResourceKey("TextSecondary"));

        var content = new Grid();
        content.Children.Add(dashed);
        content.Children.Add(plus);

        var button = new Button
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Focusable = false,
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.45,
            ToolTip = enabled ? "添加颜色" : "最多 16 色",
            Content = content,
        };
        AutomationProperties.SetName(button, "添加颜色");
        button.Click += (_, _) => BeginAdd();
        return button;
    }

    private FrameworkElement CreateColorEditor(int? index, string? hex)
    {
        var error = new TextBlock
        {
            Text = InvalidHexMessage,
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        error.SetResourceReference(TextBlock.ForegroundProperty, ThemeTokens.ResourceKey("Danger"));

        var preview = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(3),
            Background = CreateBrush(ParseColor(hex)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        preview.SetResourceReference(Border.BorderBrushProperty, ThemeTokens.ResourceKey("Stroke"));

        var previewButton = new Button
        {
            Width = 20,
            Height = 20,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 8, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            // Keeps keyboard focus on the HEX box until the popup takes it, so
            // the draft cannot be cancelled before the picker opens.
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "点击取色",
            Content = preview,
        };
        AutomationProperties.SetName(previewButton, "打开取色器");

        var box = new HcTextBox
        {
            Width = 96,
            MaxLength = 7,
            // The new-colour draft starts empty; only the placeholder shows
            // #RRGGBB so Enter does not immediately fail on the literal text.
            Text = hex ?? string.Empty,
            VerticalAlignment = VerticalAlignment.Center,
        };
        HandyControl.Controls.InfoElement.SetPlaceholder(box, PlaceholderHex);
        AutomationProperties.SetName(box, "自定义色板 HEX");
        box.TextChanged += (_, _) =>
            preview.Background = CreateBrush(ColorHex.TryParse(box.Text, out var typed) ? typed : MediaColors.Transparent);

        previewButton.Click += (_, _) =>
        {
            _pickerIndex = index;
            _pickerBox = box;
            _pickerError = error;
            _pickerOpen = true;
            var current = ColorHex.TryParse(box.Text, out var typed) ? typed : MediaColors.White;
            _picker.Open(current, previewButton);
        };

        var presets = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var preset in ColorPresets.Hex)
        {
            presets.Children.Add(CreatePresetSwatch(preset, error, index));
        }

        var inputRow = new DockPanel { LastChildFill = false };
        inputRow.Children.Add(previewButton);
        inputRow.Children.Add(box);

        var root = new StackPanel();
        root.Children.Add(inputRow);
        root.Children.Add(presets);
        root.Children.Add(error);

        _activeBox = box;
        _activeError = error;
        _activeIndex = index;

        if (index is null)
        {
            box.Loaded += (_, _) =>
            {
                box.Focus();
                box.SelectAll();
            };
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitEditor(index, box, error, revertInvalid: false);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (index is null)
                {
                    CancelAdd();
                }
                else
                {
                    ResetEditor(index.Value, box, error);
                }

                e.Handled = true;
            }
        };

        box.LostKeyboardFocus += (_, _) =>
        {
            if (_rendering || _disposed)
            {
                return;
            }

            if (!ShouldHandleFocusLoss(_pickerOpen))
            {
                return;
            }

            // An external change that collapses the editor (palette no longer
            // 自定义) or disables it (single-colour mode) also moves focus; that
            // must not turn the draft into a write-back.
            if (_session is not null
                && (_session.Current.Appearance.Palette != PalettePreset.Custom || !IsEnabled))
            {
                _adding = false;
                _expandedIndex = -1;
                Render();
                return;
            }

            if (index is null)
            {
                // The new-colour editor only commits on Enter or a preset click;
                // leaving the box abandons the draft without writing anything.
                CancelAdd();
            }
            else
            {
                CommitEditor(index, box, error, revertInvalid: true);
            }
        };

        return root;
    }

    private FrameworkElement CreatePresetSwatch(string hex, TextBlock error, int? index)
    {
        var button = new Button
        {
            Width = 18,
            Height = 18,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 4, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = hex,
            Content = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                Background = CreateBrush(ParseColor(hex)),
                BorderThickness = new Thickness(1),
            },
        };
        ((Border)button.Content).SetResourceReference(
            Border.BorderBrushProperty,
            ThemeTokens.ResourceKey("Stroke"));
        AutomationProperties.SetName(button, $"预设颜色 {hex}");
        button.Click += (_, _) => ApplyPreset(hex, error, index);
        return button;
    }

    private void ApplyPreset(string hex, TextBlock error, int? index)
    {
        if (_disposed || _rendering)
        {
            return;
        }

        if (IsDuplicate(index ?? -1, hex))
        {
            ShowError(error, DuplicateMessage);
            return;
        }

        error.Visibility = Visibility.Collapsed;
        if (index is int current)
        {
            TryUpdateColor(current, hex);
        }
        else
        {
            TryAddColor(hex);
        }
    }

    private void CommitEditor(int? index, TextBox box, TextBlock error, bool revertInvalid)
    {
        if (_disposed || _rendering)
        {
            return;
        }

        if (index is int currentIndex && (currentIndex < 0 || currentIndex >= _editor.Colors.Count))
        {
            return;
        }

        if (!ColorHex.TryParse(box.Text, out var color))
        {
            if (revertInvalid)
            {
                RevertOrCancel(index, box, error);
            }
            else
            {
                ShowError(error, InvalidHexMessage);
            }

            return;
        }

        var hex = ColorHex.ToHex(color);
        if (IsDuplicate(index ?? -1, hex))
        {
            if (revertInvalid)
            {
                RevertOrCancel(index, box, error);
            }
            else
            {
                ShowError(error, DuplicateMessage);
            }

            return;
        }

        error.Visibility = Visibility.Collapsed;
        if (index is int current)
        {
            if (!string.Equals(_editor.Colors[current], hex, StringComparison.Ordinal))
            {
                TryUpdateColor(current, hex);
            }
        }
        else
        {
            TryAddColor(hex);
        }
    }

    private void RevertOrCancel(int? index, TextBox box, TextBlock error)
    {
        if (index is int current && current >= 0 && current < _editor.Colors.Count)
        {
            box.Text = _editor.Colors[current];
            error.Visibility = Visibility.Collapsed;
            return;
        }

        CancelAdd();
    }

    private void ResetEditor(int index, TextBox box, TextBlock error)
    {
        if (index >= 0 && index < _editor.Colors.Count)
        {
            box.Text = _editor.Colors[index];
        }

        error.Visibility = Visibility.Collapsed;
    }

    private void CommitActiveEditor(bool revertInvalid)
    {
        if (_activeBox is null || _activeError is null)
        {
            return;
        }

        var box = _activeBox;
        var error = _activeError;
        var index = _activeIndex;
        _activeBox = null;
        _activeError = null;
        _activeIndex = null;

        CommitEditor(index, box, error, revertInvalid);
    }

    private void ToggleExpanded(int index)
    {
        if (_disposed)
        {
            return;
        }

        CommitActiveEditor(revertInvalid: true);
        _adding = false;
        _expandedIndex = _expandedIndex == index ? -1 : index;
        Render();
    }

    private void BeginAdd()
    {
        if (_disposed || !_editor.CanAdd)
        {
            return;
        }

        CommitActiveEditor(revertInvalid: true);
        _adding = true;
        _expandedIndex = -1;
        Render();
    }

    private void CancelAdd()
    {
        if (!_adding)
        {
            return;
        }

        _adding = false;
        Render();
    }

    private void OnPickerConfirmed(object? sender, Color color)
    {
        _pickerOpen = false;
        ApplyPickedColor(_pickerIndex, color, _pickerError);
    }

    private void OnPickerCanceled(object? sender, EventArgs e)
    {
        _pickerOpen = false;
        if (_pickerBox is { } box && box.IsVisible)
        {
            Keyboard.Focus(box);
        }
    }

    private void ClosePicker()
    {
        _pickerOpen = false;
        _picker.Close();
    }

    private void OnAddRequested(object sender, RoutedEventArgs e) => BeginAdd();

    private void OnDragMoveRequested(int fromIndex, int toIndex) => MoveColor(fromIndex, toIndex);

    // Listening on the view (not the swatch) keeps tracking alive when the
    // pointer leaves the 20x20 swatch quickly; no mouse capture is used because
    // that would swallow the swatch and delete-button clicks.
    private void OnViewMouseMove(object sender, MouseEventArgs e)
    {
        if (_drag.StartDrag(e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(_drag.ClearClickSuppression));
        }
    }

    private void OnViewPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _drag.EndClick();

    // Any new press starts from a clean drag state. The swatch's own preview
    // handler then calls BeginTracking, so a stale source from a missed mouse-up
    // can never start a drag from the hex box or blank space.
    private void OnViewPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _drag.EndClick();

    private bool IsDuplicate(int exceptIndex, string hex)
    {
        for (var i = 0; i < _editor.Colors.Count; i++)
        {
            if (i != exceptIndex
                && string.Equals(_editor.Colors[i], hex, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ColorsEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static void ShowError(TextBlock error, string message)
    {
        error.Text = message;
        error.Visibility = Visibility.Visible;
    }

    private static Color ParseColor(string? hex) =>
        ColorHex.TryParse(hex, out var color) ? color : MediaColors.Transparent;

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
