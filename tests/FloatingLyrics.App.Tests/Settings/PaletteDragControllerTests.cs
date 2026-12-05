using System;
using System.Collections.Generic;
using System.Windows.Controls;
using FloatingLyrics.App.Settings.Controls;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The drag state machine used by the palette editor. The drag executor is
/// injected, so these tests cover the threshold, the payload, the drop callback,
/// the click-without-drag reset and the post-drag click suppression without
/// opening a real modal drag loop.
/// </summary>
public class PaletteDragControllerTests
{
    [StaFact]
    public void StartDrag_BelowThreshold_DoesNotRunTheDragLoop()
    {
        var drags = 0;
        var controller = new PaletteDragController((_, _) =>
        {
            drags++;
            return DragDropEffects.Move;
        });
        controller.BeginTracking(new Grid(), 0, new Point(10, 10));

        Assert.False(controller.StartDrag(new Point(12, 12), leftButtonPressed: true));
        Assert.Equal(0, drags);
    }

    [StaFact]
    public void StartDrag_AboveThreshold_RunsTheDragLoopWithTheSourceIndex()
    {
        object? payload = null;
        var controller = new PaletteDragController((_, data) =>
        {
            payload = data.GetData(PaletteDragController.DataFormat);
            return DragDropEffects.Move;
        });
        controller.BeginTracking(new Grid(), 3, new Point(0, 0));

        Assert.True(controller.StartDrag(new Point(10, 0), leftButtonPressed: true));

        Assert.Equal(3, payload);
        Assert.False(controller.CanDrop);
    }

    [StaFact]
    public void StartDrag_WithoutAButtonPress_DoesNotRunTheDragLoop()
    {
        var drags = 0;
        var controller = new PaletteDragController((_, _) =>
        {
            drags++;
            return DragDropEffects.Move;
        });
        controller.BeginTracking(new Grid(), 0, new Point(0, 0));

        Assert.False(controller.StartDrag(new Point(10, 0), leftButtonPressed: false));
        Assert.Equal(0, drags);
    }

    [StaFact]
    public void Drop_RequestsExactlyOneMove()
    {
        var moves = new List<(int From, int To)>();
        var controller = new PaletteDragController();
        controller.MoveRequested += (from, to) => moves.Add((from, to));

        Assert.True(controller.Drop(3, new DataObject(PaletteDragController.DataFormat, 1)));

        var move = Assert.Single(moves);
        Assert.Equal((1, 3), move);
    }

    [StaFact]
    public void Drop_OnTheSameIndex_DoesNotRequestAMove()
    {
        var moves = 0;
        var controller = new PaletteDragController();
        controller.MoveRequested += (_, _) => moves++;

        Assert.True(controller.Drop(1, new DataObject(PaletteDragController.DataFormat, 1)));
        Assert.Equal(0, moves);
    }

    [StaFact]
    public void Drop_WithoutThePalettePayload_DoesNotRequestAMove()
    {
        var moves = 0;
        var controller = new PaletteDragController();
        controller.MoveRequested += (_, _) => moves++;

        Assert.False(controller.Drop(2, new DataObject()));
        Assert.False(controller.Drop(2, new DataObject("other", 1)));
        Assert.Equal(0, moves);
    }

    [StaFact]
    public void EndClick_ClearsTheTrackedIndexSoALaterDragOverIsNotValid()
    {
        var drags = 0;
        var controller = new PaletteDragController((_, _) =>
        {
            drags++;
            return DragDropEffects.Move;
        });
        controller.BeginTracking(new Grid(), 0, new Point(0, 0));

        Assert.True(controller.CanDrop);

        controller.EndClick();

        Assert.False(controller.CanDrop);
        Assert.False(controller.StartDrag(new Point(10, 10), leftButtonPressed: true));
        Assert.Equal(0, drags);
    }

    [StaFact]
    public void ClickSuppression_IsConsumedOnceAfterADrag()
    {
        var controller = new PaletteDragController((_, _) => DragDropEffects.Move);
        controller.BeginTracking(new Grid(), 0, new Point(0, 0));

        Assert.True(controller.StartDrag(new Point(10, 0), leftButtonPressed: true));
        Assert.True(controller.SuppressClick);
        Assert.True(controller.ConsumeClickSuppression());
        Assert.False(controller.SuppressClick);
        Assert.False(controller.ConsumeClickSuppression());
    }

    [StaFact]
    public void ClearClickSuppression_ResetsTheFlagWhenNoClickFollows()
    {
        var controller = new PaletteDragController((_, _) => DragDropEffects.Move);
        controller.BeginTracking(new Grid(), 0, new Point(0, 0));
        controller.StartDrag(new Point(10, 0), leftButtonPressed: true);

        controller.ClearClickSuppression();

        Assert.False(controller.SuppressClick);
    }
}
