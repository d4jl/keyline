using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class RecordingBuilderLiveTests
{
    private static RecordedInput KeyDown(double t, int vk = 0x41, int scan = 0x1E) =>
        new(RecordedInputKind.KeyDown, vk, scan, t);

    private static RecordedInput KeyUp(double t, int vk = 0x41, int scan = 0x1E) =>
        new(RecordedInputKind.KeyUp, vk, scan, t);

    private static RecordedInput MouseDown(double t, MouseButtonKind button = MouseButtonKind.Left) =>
        new(RecordedInputKind.MouseButtonDown, (int)button, 0, t);

    private static RecordedInput MouseUp(double t, MouseButtonKind button = MouseButtonKind.Left) =>
        new(RecordedInputKind.MouseButtonUp, (int)button, 0, t);

    private static RecordedInput Wheel(double t, int delta) =>
        new(RecordedInputKind.MouseWheel, 0, 0, t, delta);

    private static void AssertActionsEqual(IReadOnlyList<MacroAction> expected, IReadOnlyList<MacroAction> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Type, actual[i].Type);
            Assert.Equal(expected[i].Code, actual[i].Code);
            Assert.Equal(expected[i].ScanCode, actual[i].ScanCode);
            Assert.Equal(expected[i].WheelDelta, actual[i].WheelDelta);
            Assert.Equal(expected[i].DelayBeforeMs, actual[i].DelayBeforeMs);
            Assert.Equal(expected[i].HoldMs, actual[i].HoldMs);
        }
    }

    [Fact]
    public void SingleHeldKey_HoldGrowsWithNow()
    {
        var events = new[] { KeyDown(0) };

        var early = Assert.Single(MacroRecordingBuilder.BuildLive(events, 120));
        Assert.Equal(MacroActionType.KeyPress, early.Type);
        Assert.Equal(0x41, early.Code);
        Assert.Equal(0x1E, early.ScanCode);
        Assert.Equal(0, early.DelayBeforeMs);
        Assert.Equal(120, early.HoldMs);

        var later = Assert.Single(MacroRecordingBuilder.BuildLive(events, 500));
        Assert.Equal(0, later.DelayBeforeMs);
        Assert.Equal(500, later.HoldMs);
    }

    [Fact]
    public void HeldKeyAfterCompletedAction_UsesPreviousEndForDelayAndNowForHold()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyUp(50, 0x41, 0x1E),
            KeyDown(200, 0x42, 0x30),
        };

        var actions = MacroRecordingBuilder.BuildLive(events, 600);

        Assert.Equal(2, actions.Count);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(0, actions[0].DelayBeforeMs);
        Assert.Equal(50, actions[0].HoldMs);

        Assert.Equal(0x42, actions[1].Code);
        Assert.Equal(150, actions[1].DelayBeforeMs); // 200 - 50
        Assert.Equal(400, actions[1].HoldMs); // 600 - 200
    }

    [Fact]
    public void MouseButtonHeld_ProducesMousePressWithGrowingHold()
    {
        var events = new[] { MouseDown(100, MouseButtonKind.Right) };

        var action = Assert.Single(MacroRecordingBuilder.BuildLive(events, 450));
        Assert.Equal(MacroActionType.MouseButtonPress, action.Type);
        Assert.Equal((int)MouseButtonKind.Right, action.Code);
        Assert.Equal(100, action.DelayBeforeMs);
        Assert.Equal(350, action.HoldMs);
    }

    [Fact]
    public void MultipleHeldKeys_RecordAsDownActionsAndCloseWithUpActionsAtNow()
    {
        var events = new[]
        {
            KeyDown(400, 0x43, 0x2E),
            KeyDown(100, 0x41, 0x1E),
            MouseDown(250, MouseButtonKind.Left),
            KeyDown(250, 0x42, 0x30),
        };

        var actions = MacroRecordingBuilder.BuildLive(events, 700);

        Assert.Equal(8, actions.Count);
        Assert.Equal(MacroActionType.KeyDown, actions[0].Type);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(100, actions[0].DelayBeforeMs);

        // Mouse down and key B down share timestamp 250; input order is preserved.
        Assert.Equal(MacroActionType.MouseButtonDown, actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, actions[1].Code);
        Assert.Equal(150, actions[1].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[2].Type);
        Assert.Equal(0x42, actions[2].Code);
        Assert.Equal(0, actions[2].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[3].Type);
        Assert.Equal(0x43, actions[3].Code);
        Assert.Equal(150, actions[3].DelayBeforeMs);

        // Still-held inputs close with Up actions ordered by their down time.
        Assert.Equal(MacroActionType.KeyUp, actions[4].Type);
        Assert.Equal(0x41, actions[4].Code);
        Assert.Equal(300, actions[4].DelayBeforeMs);

        Assert.Equal(MacroActionType.MouseButtonUp, actions[5].Type);
        Assert.Equal((int)MouseButtonKind.Left, actions[5].Code);
        Assert.Equal(0, actions[5].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[6].Type);
        Assert.Equal(0x42, actions[6].Code);

        Assert.Equal(MacroActionType.KeyUp, actions[7].Type);
        Assert.Equal(0x43, actions[7].Code);
    }

    [Fact]
    public void HeldKeyAndWheel_UsesSequentialCursorEnd()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyUp(50, 0x41, 0x1E),
            KeyDown(100, 0x42, 0x30),
            Wheel(300, 120),
        };

        var actions = MacroRecordingBuilder.BuildLive(events, 500);

        Assert.Equal(3, actions.Count);
        Assert.Equal(MacroActionType.KeyPress, actions[0].Type);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(0, actions[0].DelayBeforeMs);
        Assert.Equal(50, actions[0].HoldMs);

        Assert.Equal(MacroActionType.MouseWheel, actions[1].Type);
        Assert.Equal(120, actions[1].WheelDelta);
        Assert.Equal(250, actions[1].DelayBeforeMs); // 300 - 50

        // The held key started before the wheel finished, so its delay clamps to 0 and its hold ends at nowMs.
        Assert.Equal(MacroActionType.KeyPress, actions[2].Type);
        Assert.Equal(0x42, actions[2].Code);
        Assert.Equal(0, actions[2].DelayBeforeMs);
        Assert.Equal(400, actions[2].HoldMs); // 500 - 100
    }

    [Fact]
    public void NowEarlierThanLatestEvent_IsClampedToLatestEventTime()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyDown(400, 0x42, 0x30),
            KeyUp(500, 0x42, 0x30),
        };

        var actions = MacroRecordingBuilder.BuildLive(events, 100);

        Assert.Equal(4, actions.Count);
        Assert.Equal(MacroActionType.KeyDown, actions[0].Type);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(0, actions[0].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[1].Type);
        Assert.Equal(0x42, actions[1].Code);
        Assert.Equal(400, actions[1].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[2].Type);
        Assert.Equal(0x42, actions[2].Code);
        Assert.Equal(100, actions[2].DelayBeforeMs);

        // Held key closes at the latest event time (500), not the earlier nowMs (100).
        Assert.Equal(MacroActionType.KeyUp, actions[3].Type);
        Assert.Equal(0x41, actions[3].Code);
        Assert.Equal(0, actions[3].DelayBeforeMs);
    }

    [Fact]
    public void EmptyInput_ReturnsEmptyList()
    {
        Assert.Empty(MacroRecordingBuilder.BuildLive(Array.Empty<RecordedInput>(), 500));
        Assert.Empty(MacroRecordingBuilder.BuildLive(null!, 500));
    }

    [Fact]
    public void AtMomentOfRelease_BuildLiveEqualsBuild()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyUp(50, 0x41, 0x1E),
            KeyDown(200, 0x42, 0x30),
            KeyUp(500, 0x42, 0x30),
            Wheel(550, -120),
            MouseDown(600, MouseButtonKind.Middle),
            MouseUp(640, MouseButtonKind.Middle),
        };
        var releaseTime = events.Max(e => e.TimestampMs);

        var built = MacroRecordingBuilder.Build(events);
        var live = MacroRecordingBuilder.BuildLive(events, releaseTime);

        AssertActionsEqual(built, live);

        // Also with a key released after a simultaneous down/up pair.
        var quick = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyUp(0, 0x41, 0x1E),
            KeyDown(100, 0x42, 0x30),
            KeyUp(100, 0x42, 0x30),
        };
        AssertActionsEqual(
            MacroRecordingBuilder.Build(quick),
            MacroRecordingBuilder.BuildLive(quick, 100));
    }

    [Fact]
    public void CompletedActions_AreUnaffectedByNow()
    {
        var events = new[]
        {
            KeyDown(0), KeyUp(40),
            KeyDown(100, 0x42, 0x30), KeyUp(160, 0x42, 0x30),
            Wheel(200, 120),
            MouseDown(250), MouseUp(280),
        };

        var atLatest = MacroRecordingBuilder.BuildLive(events, 280);
        var muchLater = MacroRecordingBuilder.BuildLive(events, 5000);
        var built = MacroRecordingBuilder.Build(events);

        AssertActionsEqual(built, atLatest);
        AssertActionsEqual(built, muchLater);
    }

    [Fact]
    public void DuplicateDownsUpsWithoutDownsAndDuplicateUps_AreStillIgnored()
    {
        var events = new[]
        {
            KeyUp(10, 0x42, 0x30),
            KeyDown(20, 0x41, 0x1E),
            KeyDown(50, 0x41, 0x1E), // duplicate down ignored
            KeyUp(80, 0x41, 0x1E),
            KeyUp(120, 0x41, 0x1E), // duplicate up ignored
            MouseDown(130, MouseButtonKind.Left),
            MouseDown(150, MouseButtonKind.Left), // duplicate mouse down ignored, still held at snapshot
            MouseUp(200, MouseButtonKind.Right), // up without down ignored
        };

        var actions = MacroRecordingBuilder.BuildLive(events, 500);

        Assert.Equal(2, actions.Count);
        Assert.Equal(MacroActionType.KeyPress, actions[0].Type);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(20, actions[0].DelayBeforeMs);
        Assert.Equal(60, actions[0].HoldMs); // 80 - 20, completed before now

        Assert.Equal(MacroActionType.MouseButtonPress, actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, actions[1].Code);
        Assert.Equal(50, actions[1].DelayBeforeMs); // 130 - previous end (80)
        Assert.Equal(370, actions[1].HoldMs); // 500 - 130
    }

    [Fact]
    public void UnsortedEvents_AreStableSortedForLiveSnapshots()
    {
        var events = new[]
        {
            Wheel(300, 60),
            KeyDown(0, 0x42, 0x30),
            KeyDown(100, 0x41, 0x1E),
        };

        var actions = MacroRecordingBuilder.BuildLive(events, 400);

        // Overlapping held keys emit explicit down actions; the wheel stays chronological and keys close at the end.
        Assert.Equal(5, actions.Count);
        Assert.Equal(MacroActionType.KeyDown, actions[0].Type);
        Assert.Equal(0x42, actions[0].Code);
        Assert.Equal(0, actions[0].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[1].Type);
        Assert.Equal(0x41, actions[1].Code);
        Assert.Equal(100, actions[1].DelayBeforeMs);

        Assert.Equal(MacroActionType.MouseWheel, actions[2].Type);
        Assert.Equal(60, actions[2].WheelDelta);
        Assert.Equal(200, actions[2].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[3].Type);
        Assert.Equal(0x42, actions[3].Code);
        Assert.Equal(100, actions[3].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[4].Type);
        Assert.Equal(0x41, actions[4].Code);
        Assert.Equal(0, actions[4].DelayBeforeMs);
    }
}
