using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class RecordingBuilderTests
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

    [Fact]
    public void EmptyInput_ReturnsEmptyList()
    {
        Assert.Empty(MacroRecordingBuilder.Build(Array.Empty<RecordedInput>()));
        Assert.Empty(MacroRecordingBuilder.Build(null!));
    }

    [Fact]
    public void A_Wait500_B_ProducesTwoKeyPressesWithGapAsDelay()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyUp(50, 0x41, 0x1E),
            KeyDown(550, 0x42, 0x30),
            KeyUp(600, 0x42, 0x30),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(2, actions.Count);
        Assert.Equal(MacroActionType.KeyPress, actions[0].Type);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(0x1E, actions[0].ScanCode);
        Assert.Equal(0, actions[0].DelayBeforeMs);
        Assert.Equal(50, actions[0].HoldMs);

        Assert.Equal(MacroActionType.KeyPress, actions[1].Type);
        Assert.Equal(0x42, actions[1].Code);
        Assert.Equal(0x30, actions[1].ScanCode);
        Assert.Equal(500, actions[1].DelayBeforeMs);
        Assert.Equal(50, actions[1].HoldMs);
    }

    [Fact]
    public void HoldDuration_IsMeasuredFromDownToUp()
    {
        var actions = MacroRecordingBuilder.Build(new[] { KeyDown(100), KeyUp(400) });

        var action = Assert.Single(actions);
        Assert.Equal(100, action.DelayBeforeMs);
        Assert.Equal(300, action.HoldMs);
    }

    [Fact]
    public void SameTimestampDownAndUp_UsesMinimumHoldAndDelay()
    {
        var actions = MacroRecordingBuilder.Build(new[] { KeyDown(100), KeyUp(100) });

        var action = Assert.Single(actions);
        Assert.Equal(100, action.DelayBeforeMs);
        Assert.Equal(1, action.HoldMs);
    }

    [Fact]
    public void MouseButtons_AreGroupedWithButtonCode()
    {
        var events = new[]
        {
            MouseDown(0, MouseButtonKind.Left),
            MouseUp(30, MouseButtonKind.Left),
            MouseDown(100, MouseButtonKind.Right),
            MouseUp(120, MouseButtonKind.Right),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(2, actions.Count);
        Assert.Equal(MacroActionType.MouseButtonPress, actions[0].Type);
        Assert.Equal((int)MouseButtonKind.Left, actions[0].Code);
        Assert.Equal(0, actions[0].DelayBeforeMs);
        Assert.Equal(30, actions[0].HoldMs);

        Assert.Equal(MacroActionType.MouseButtonPress, actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Right, actions[1].Code);
        Assert.Equal(70, actions[1].DelayBeforeMs);
        Assert.Equal(20, actions[1].HoldMs);
    }

    [Fact]
    public void WheelEvents_KeepDeltaAndUseCursorEndForDelay()
    {
        var events = new[]
        {
            KeyDown(0),
            KeyUp(40),
            Wheel(100, -120),
            Wheel(150, 120),
            KeyDown(200, 0x42, 0x30),
            KeyUp(250, 0x42, 0x30),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(4, actions.Count);
        Assert.Equal(MacroActionType.KeyPress, actions[0].Type);

        Assert.Equal(MacroActionType.MouseWheel, actions[1].Type);
        Assert.Equal(-120, actions[1].WheelDelta);
        Assert.Equal(60, actions[1].DelayBeforeMs);

        Assert.Equal(MacroActionType.MouseWheel, actions[2].Type);
        Assert.Equal(120, actions[2].WheelDelta);
        Assert.Equal(50, actions[2].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyPress, actions[3].Type);
        Assert.Equal(0x42, actions[3].Code);
        Assert.Equal(50, actions[3].DelayBeforeMs);
        Assert.Equal(50, actions[3].HoldMs);
    }

    [Fact]
    public void UnmatchedDown_IsClosedAtLatestEventAndEmittedInDownOrder()
    {
        var events = new[]
        {
            KeyDown(100, 0x41, 0x1E),
            KeyDown(500, 0x42, 0x30),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(2, actions.Count);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(100, actions[0].DelayBeforeMs);
        Assert.Equal(400, actions[0].HoldMs); // ended at latest event time (500)

        Assert.Equal(0x42, actions[1].Code);
        Assert.Equal(0, actions[1].DelayBeforeMs);
        Assert.Equal(1, actions[1].HoldMs); // latest (500) is before start+1, so minimum 1 ms
    }

    [Fact]
    public void OverlappingUnmatchedDown_RecordsExplicitDownAndUpActions()
    {
        var events = new[]
        {
            MouseDown(100, MouseButtonKind.Middle),
            KeyDown(300, 0x41, 0x1E),
            KeyUp(350, 0x41, 0x1E),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(4, actions.Count);
        Assert.Equal(MacroActionType.MouseButtonDown, actions[0].Type);
        Assert.Equal((int)MouseButtonKind.Middle, actions[0].Code);
        Assert.Equal(100, actions[0].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[1].Type);
        Assert.Equal(0x41, actions[1].Code);
        Assert.Equal(200, actions[1].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[2].Type);
        Assert.Equal(0x41, actions[2].Code);
        Assert.Equal(50, actions[2].DelayBeforeMs);

        Assert.Equal(MacroActionType.MouseButtonUp, actions[3].Type);
        Assert.Equal((int)MouseButtonKind.Middle, actions[3].Code);
        Assert.Equal(0, actions[3].DelayBeforeMs);
    }

    [Fact]
    public void DuplicateDowns_AreIgnored()
    {
        var actions = MacroRecordingBuilder.Build(new[]
        {
            KeyDown(0),
            KeyDown(50),
            KeyUp(100),
        });

        var action = Assert.Single(actions);
        Assert.Equal(0, action.DelayBeforeMs);
        Assert.Equal(100, action.HoldMs);
    }

    [Fact]
    public void DuplicateUpsAndUpsWithoutDowns_AreIgnored()
    {
        var events = new[]
        {
            KeyUp(10, 0x42, 0x30),
            KeyDown(100, 0x41, 0x1E),
            KeyUp(150, 0x41, 0x1E),
            KeyUp(180, 0x41, 0x1E),
            MouseUp(200, MouseButtonKind.Left),
        };

        var action = Assert.Single(MacroRecordingBuilder.Build(events));
        Assert.Equal(0x41, action.Code);
        Assert.Equal(100, action.DelayBeforeMs);
        Assert.Equal(50, action.HoldMs);
    }

    [Fact]
    public void OverlappingHolds_RecordAsExplicitDownUpActions()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyDown(20, 0x42, 0x30),
            KeyUp(100, 0x41, 0x1E),
            KeyUp(150, 0x42, 0x30),
            KeyDown(200, 0x43, 0x2E),
            KeyUp(220, 0x43, 0x2E),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(6, actions.Count);
        Assert.Equal(MacroActionType.KeyDown, actions[0].Type);
        Assert.Equal(0x41, actions[0].Code);
        Assert.Equal(0, actions[0].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[1].Type);
        Assert.Equal(0x42, actions[1].Code);
        Assert.Equal(20, actions[1].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[2].Type);
        Assert.Equal(0x41, actions[2].Code);
        Assert.Equal(80, actions[2].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[3].Type);
        Assert.Equal(0x42, actions[3].Code);
        Assert.Equal(50, actions[3].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyDown, actions[4].Type);
        Assert.Equal(0x43, actions[4].Code);
        Assert.Equal(50, actions[4].DelayBeforeMs);

        Assert.Equal(MacroActionType.KeyUp, actions[5].Type);
        Assert.Equal(0x43, actions[5].Code);
        Assert.Equal(20, actions[5].DelayBeforeMs);
    }

    [Fact]
    public void UnsortedInput_IsStableSortedWithoutMutatingInput()
    {
        var events = new List<RecordedInput>
        {
            KeyDown(300, 0x42, 0x30),
            Wheel(0, 120),
            KeyDown(0, 0x41, 0x1E),
            KeyUp(50, 0x41, 0x1E),
            KeyUp(350, 0x42, 0x30),
        };
        var snapshot = events.ToList();

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(snapshot, events);
        Assert.Equal(3, actions.Count);
        Assert.Equal(MacroActionType.MouseWheel, actions[0].Type);
        Assert.Equal(0, actions[0].DelayBeforeMs);
        Assert.Equal(0x41, actions[1].Code);
        Assert.Equal(0, actions[1].DelayBeforeMs);
        Assert.Equal(0x42, actions[2].Code);
        Assert.Equal(250, actions[2].DelayBeforeMs); // 300 - 50
    }

    [Fact]
    public void EqualTimestamps_PreserveInputOrder()
    {
        var events = new[]
        {
            KeyDown(0, 0x41, 0x1E),
            KeyDown(0, 0x42, 0x30),
            KeyUp(0, 0x42, 0x30),
            KeyUp(0, 0x41, 0x1E),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(2, actions.Count);
        Assert.Equal(0x42, actions[0].Code);
        Assert.Equal(1, actions[0].HoldMs);
        Assert.Equal(0x41, actions[1].Code);
        Assert.Equal(1, actions[1].HoldMs);
    }

    [Fact]
    public void NegativeTimestamps_AreClampedToZero()
    {
        var actions = MacroRecordingBuilder.Build(new[]
        {
            KeyDown(-100),
            KeyUp(20),
        });

        var action = Assert.Single(actions);
        Assert.Equal(0, action.DelayBeforeMs);
        Assert.Equal(20, action.HoldMs);
    }

    [Fact]
    public void NoWaitActionsAreEmitted()
    {
        var events = new[]
        {
            KeyDown(0), KeyUp(10),
            KeyDown(510, 0x42, 0x30), KeyUp(520, 0x42, 0x30),
            MouseDown(1000), MouseUp(1010),
            Wheel(1500, -120),
        };

        var actions = MacroRecordingBuilder.Build(events);

        Assert.Equal(4, actions.Count);
        Assert.DoesNotContain(actions, a => a.Type == MacroActionType.Wait);
        Assert.All(actions, a => Assert.True(a.DelayBeforeMs >= 0));
    }
}
