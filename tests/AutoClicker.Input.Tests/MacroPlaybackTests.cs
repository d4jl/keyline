using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class MacroPlaybackTests
{
    [Fact]
    public void Once_PlaysActionsInOrder_WithDelaysHoldsAndWheel()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Combo",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyPressAction(0x41, 0x1E, delayBeforeMs: 0, holdMs: 40),
                MacroAction.MousePressAction(MouseButtonKind.Left, delayBeforeMs: 100, holdMs: 30),
                MacroAction.WheelAction(120, delayBeforeMs: 50),
                MacroAction.WaitAction(200),
                MacroAction.KeyPressAction(0x42, 0x30, delayBeforeMs: 0, holdMs: 20),
            });
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());

        Assert.True(h.Engine.ToggleMacro("m1"));
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Combo", h.Engine.Status.Detail);
        Assert.Equal(0, h.Engine.Status.ElapsedMs);

        // t=0: F? no: A key down immediately.
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Single(h.Injector.Events);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x41, 0x1E), h.Injector.Events[0]);

        // Held for 40 ms.
        h.Time.AdvanceToMs(39);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x41, 0x1E), h.Injector.Events[1]);

        // 100 ms delay after the first action -> Left mouse at 140 ms.
        h.Time.AdvanceToMs(139);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(140);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.Equal((int)MouseButtonKind.Left, h.Injector.Events.First(e => e.Kind == FakeInputKind.MouseDown).Code);

        h.Time.AdvanceToMs(169);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(170);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);

        // Live elapsed is published (throttled) while running.
        TestWait.Until(() =>
            h.Engine.Status.Activity == EngineActivity.RunningMacro &&
            Math.Abs(h.Engine.Status.ElapsedMs - 170) < 0.01 &&
            h.Engine.Status.Detail == "Combo");

        // 50 ms delay -> wheel at 220 ms.
        h.Time.AdvanceToMs(219);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.Wheel));
        h.Time.AdvanceToMs(220);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.Wheel) == 1);
        Assert.Equal(120, h.Injector.Events.First(e => e.Kind == FakeInputKind.Wheel).Delta);

        // Wait 200 ms -> B at 420 ms.
        h.Time.AdvanceToMs(419);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(420);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x42, 0x30), h.Injector.Events.Last(e => e.Kind == FakeInputKind.KeyDown));

        h.Time.AdvanceToMs(439);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(440);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Null(h.Engine.Status.Message);

        Assert.Equal(
            new[]
            {
                FakeInputKind.KeyDown,
                FakeInputKind.KeyUp,
                FakeInputKind.MouseDown,
                FakeInputKind.MouseUp,
                FakeInputKind.Wheel,
                FakeInputKind.KeyDown,
                FakeInputKind.KeyUp,
            },
            h.Injector.Events.Select(e => e.Kind).ToArray());

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(7, h.Injector.Events.Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void RepeatCount_PlaysThreeIterations_WithLoopGapBetweenIterations()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m2",
            "Tap",
            MacroPlaybackMode.RepeatCount,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            repeatCount: 3,
            loopGapMs: 80);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("m2"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        // Gap of 80 ms after the 20 ms action -> iteration 2 starts at 100 ms.
        h.Time.AdvanceToMs(99);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(120);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

        h.Time.AdvanceToMs(199);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 3);
        h.Time.AdvanceToMs(220);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 3);

        TestWait.Status(h, EngineActivity.Idle);
        var events = h.Injector.Events;
        Assert.Equal(6, events.Count);
        Assert.Equal(3, events.Count(e => e.Kind == FakeInputKind.KeyDown && e.Code == 0x46 && e.ScanCode == 0x21));
        Assert.Equal(3, events.Count(e => e.Kind == FakeInputKind.KeyUp && e.Code == 0x46));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
    }

    [Fact]
    public void LoopUntilStopped_StopMacro_ReleasesHeldKeyImmediately()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 100) });
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());

        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        // Stop halfway through the hold: the key must be released.
        h.Time.AdvanceToMs(40);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x46, 0x21), h.Injector.Events[1]);

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void LoopUntilStopped_ToggleSameMacro_StopsAndReleasesHeldKey()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 100) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);

        // Second iteration is mid-hold at 140 ms.
        h.Time.AdvanceToMs(140);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.False(h.Engine.ToggleMacro("loop"));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(4, h.Injector.Events.Count);

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);
    }

    [Fact]
    public void MacroPlayback_Exclusivity_And_RejectedRequests()
    {
        using var h = new EngineHarness();
        var m1 = TestConfigs.RecordedMacro(
            "m1",
            "M1",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 50) });
        var m2 = TestConfigs.RecordedMacro(
            "m2",
            "M2",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x51, 0x10, 0, 10) });
        var hold = TestConfigs.HoldMacro("hold", "Hold", InputTargetKind.Key, 0x46, 0x21, 100, 40);
        h.Configure(TestConfigs.Clicker(intervalMs: 100), new[] { m1, m2, hold }, TestConfigs.ControlHotkeys());

        // Unknown id and hold-to-repeat macros cannot be toggled.
        Assert.False(h.Engine.ToggleMacro("missing"));
        Assert.False(h.Engine.ToggleMacro("hold"));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        // Another macro, clicker, and recording are ignored while m1 plays.
        Assert.False(h.Engine.ToggleMacro("m2"));
        Assert.False(h.Engine.StartClicker());
        Assert.False(h.Engine.ToggleClicker());
        Assert.False(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("M1", h.Engine.Status.Detail);

        // StopClicker/StopRecording do not affect macro playback.
        h.Engine.StopClicker();
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Once macro plays and stops; while it runs, the clicker is rejected.
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("m2"));
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.False(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void InvalidMacros_SetError_AndReturnFalse()
    {
        using var h = new EngineHarness();
        var empty = TestConfigs.RecordedMacro("empty", "Empty", MacroPlaybackMode.Once, Array.Empty<MacroAction>());
        var zeroLoop = TestConfigs.RecordedMacro(
            "zeroloop",
            "Zero Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 0) });
        var badWheel = TestConfigs.RecordedMacro(
            "badwheel",
            "Bad Wheel",
            MacroPlaybackMode.Once,
            new[] { MacroAction.WheelAction(0) });
        h.Configure(TestConfigs.Clicker(), new[] { empty, zeroLoop, badWheel });

        Assert.False(h.Engine.ToggleMacro("empty"));
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);

        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);

        Assert.False(h.Engine.ToggleMacro("zeroloop"));
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));

        Assert.False(h.Engine.ToggleMacro("badwheel"));
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);
    }

    [Fact]
    public void Macro_InjectionFailure_SetsError_AndClearErrorRecovers()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "M1",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 100) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        h.Injector.Failure = e => e.Kind == FakeInputKind.KeyDown
            ? new InvalidOperationException("blocked by fake injector")
            : null;

        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Status(h, EngineActivity.Error);
        Assert.Contains("blocked by fake injector", h.Engine.Status.Message);
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);

        // Error is sticky until cleared.
        h.Time.AdvanceToMs(1000);
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);

        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);

        // Next successful start also clears the error.
        h.Injector.Failure = null;
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(2000);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
    }

    [Fact]
    public void Macro_FailureOnRelease_ReportsError()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "M1",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 50) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        h.Injector.Failure = e => e.Kind == FakeInputKind.KeyUp
            ? new InvalidOperationException("release rejected")
            : null;

        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(50);
        TestWait.Status(h, EngineActivity.Error);
        Assert.Contains("release rejected", h.Engine.Status.Message);
    }
}
