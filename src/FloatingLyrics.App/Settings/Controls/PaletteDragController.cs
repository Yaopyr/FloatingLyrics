using System;
using System.Windows;
using DataObject = System.Windows.DataObject;
using DragDrop = System.Windows.DragDrop;
using DragDropEffects = System.Windows.DragDropEffects;
using IDataObject = System.Windows.IDataObject;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// The drag-to-reorder state machine for <see cref="PaletteEditorView"/>. It owns
/// the press position/index, the drag threshold, the <c>DoDragDrop</c> call and
/// the drop callback, and raises <see cref="MoveRequested"/> only for a real
/// reorder. The executor is injectable so the state machine can be unit-tested
/// without opening a modal drag loop.
/// </summary>
internal sealed class PaletteDragController
{
    private const double Threshold = 4;

    public const string DataFormat = "FloatingLyrics.PaletteColorIndex";

    private readonly Func<FrameworkElement, DataObject, DragDropEffects> _dragDrop;
    private FrameworkElement? _source;
    private Point _start;
    private int _index = -1;
    private bool _dragging;
    private bool _suppressClick;

    public PaletteDragController(Func<FrameworkElement, DataObject, DragDropEffects>? dragDrop = null)
    {
        _dragDrop = dragDrop ?? ((source, data) => DragDrop.DoDragDrop(source, data, DragDropEffects.Move));
    }

    /// <summary>Raised once when a drop moves the source colour to a different index.</summary>
    public event Action<int, int>? MoveRequested;

    /// <summary>
    /// Set by <see cref="StartDrag"/>. The caller must consume it on the click
    /// that follows the drag (<see cref="ConsumeClickSuppression"/>) or clear it
    /// when no click follows (<see cref="ClearClickSuppression"/>); otherwise the
    /// next real swatch click would be swallowed.
    /// </summary>
    public bool SuppressClick => _suppressClick;

    /// <summary>True while a palette drag is in progress and a swatch is a valid drop target.</summary>
    public bool CanDrop => _index >= 0;

    /// <summary>Remembers the pressed swatch and the press position.</summary>
    public void BeginTracking(FrameworkElement source, int index, Point position)
    {
        _source = source;
        _index = index;
        _start = position;
        _dragging = false;
    }

    /// <summary>
    /// Starts <c>DoDragDrop</c> once the pointer has moved past the threshold.
    /// Returns true when the drag loop ran (whether or not a drop followed).
    /// On success it sets <see cref="SuppressClick"/>: the caller must consume it
    /// on the following click or clear it if the drag produced no click.
    /// </summary>
    public bool StartDrag(Point position, bool leftButtonPressed)
    {
        if (!leftButtonPressed || _dragging || _index < 0 || _source is null)
        {
            return false;
        }

        if (Math.Abs(position.X - _start.X) < Threshold
            && Math.Abs(position.Y - _start.Y) < Threshold)
        {
            return false;
        }

        var source = _source;
        var index = _index;
        _dragging = true;
        _suppressClick = true;
        try
        {
            _dragDrop(source, new DataObject(DataFormat, index));
        }
        finally
        {
            _dragging = false;
            _index = -1;
            _source = null;
        }

        return true;
    }

    /// <summary>
    /// Ends a press without a drag. Resetting the tracked index here stops a
    /// stale press from making a later drag-over report a valid drop target.
    /// </summary>
    public void EndClick()
    {
        _index = -1;
        _source = null;
        _dragging = false;
    }

    /// <summary>Consumes the one click that follows a drag; returns false for a plain click.</summary>
    public bool ConsumeClickSuppression()
    {
        if (!_suppressClick)
        {
            return false;
        }

        _suppressClick = false;
        return true;
    }

    /// <summary>Clears the suppression when no click follows the drag.</summary>
    public void ClearClickSuppression() => _suppressClick = false;

    /// <summary>
    /// Handles a drop on a swatch. Returns true when the payload was a palette
    /// index; <see cref="MoveRequested"/> is raised only when the target differs.
    /// A drop without the palette payload (cancelled/outside) does nothing.
    /// </summary>
    public bool Drop(int targetIndex, IDataObject data)
    {
        if (!data.GetDataPresent(DataFormat) || data.GetData(DataFormat) is not int sourceIndex)
        {
            return false;
        }

        if (sourceIndex != targetIndex)
        {
            MoveRequested?.Invoke(sourceIndex, targetIndex);
        }

        return true;
    }
}
