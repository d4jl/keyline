using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class ErrorAndLifecycleTests
{
    [Fact]
    public void InvalidClickerConfig_SetsError_IsSticky_AndClearErrorReturnsIdle()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 0, repeat: RepeatMode.FixedCount, repeatCount: 1));

        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Equal(EngineActivity.Error, h.StatusSnapshot()[^1].Activity);
        Assert.Empty(h.Injector.Events);

        // Error is sticky: stop requests for other activities do nothing.
        h.Engine.StopClicker();
        h.Engine.StopMacro();
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));

        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);

        // ClearError while idle does nothing and does not publish a status.
        int count = h.StatusCount;
        h.Engine.ClearError();
        Assert.Equal(count, h.StatusCount);

        // StopAll also clears a sticky error.
        Assert.False(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        h.Engine.StopAll();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
    }

    [Fact]
    public void FailedStartFromFixedPointWithoutCapturedPoint_ReportsReadableValidationMessage()
    {
        using var h = new EngineHarness();
        var config = TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 1, position: PositionMode.FixedPoint);
        config.HasFixedPoint = false;
        h.Configure(config);

        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.Contains("fixed point", h.Engine.Status.Message, StringComparison.OrdinalIgnoreCase);

        h.Engine.ClearError();
        config.HasFixedPoint = true;
        config.FixedX = 10;
        config.FixedY = 20;
        config.RepeatCount = 2;
        h.Configure(config);
        Assert.True(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void NextSuccessfulStart_ClearsPreviousError_ForClickerAndRecording()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 0, repeat: RepeatMode.FixedCount, repeatCount: 1));

        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);

        // Recording can start from Error and clears it (immediately, no countdown).
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var emptyRecording = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, emptyRecording.Reason);
        Assert.Empty(emptyRecording.Actions);

        // Error again, then a valid clicker start clears it.
        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2));
        Assert.True(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Null(h.Engine.Status.Message);
        Assert.Equal(2, h.Engine.Status.ClickCount);
    }

    [Fact]
    public void InjectorFailure_DuringClicker_SetsError_AndStaysSticky()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 3));
        h.Injector.Failure = e => e.Kind == FakeInputKind.MouseDown
            ? new InvalidOperationException("SendInput was blocked")
            : null;

        Assert.True(h.Engine.StartClicker());
        TestWait.Status(h, EngineActivity.Error);
        Assert.Contains("SendInput was blocked", h.Engine.Status.Message);
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);

        // Clearing the error and starting again fails on the injector once more.
        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.True(h.Engine.StartClicker());
        TestWait.Status(h, EngineActivity.Error);
        Assert.Contains("SendInput was blocked", h.Engine.Status.Message);
        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Fix the injector: the next start succeeds and clears the error.
        h.Injector.Failure = null;
        h.Injector.Clear();
        Assert.True(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(1200);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, h.Engine.Status.ClickCount);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void StopAll_StopsLoopingMacroMidHold_AndReleasesKey()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 100) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(40);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));

        h.Engine.StopAll();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x46, 0x21), h.Injector.Events[1]);

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void StopAll_WhileIdle_IsNoOp()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker());
        int count = h.StatusCount;
        h.Engine.StopAll();
        Assert.Equal(count, h.StatusCount);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Dispose_StopsActiveClicker_Unhooks_DisposesWaiter_AndIsIdempotent()
    {
        var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.UntilStopped));

        Assert.Equal(1, h.Hook.StartCount);
        Assert.True(h.Hook.Started);
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        h.Engine.Dispose();
        h.Engine.Dispose(); // idempotent

        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.True(h.Hook.Disposed);
        Assert.Equal(1, h.Hook.DisposeCount);
        Assert.Equal(1, h.Hook.StartCount);
        Assert.True(h.Time.Disposed);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // Public methods after Dispose are safe no-ops / return false.
        Assert.False(h.Engine.StartClicker());
        Assert.False(h.Engine.ToggleClicker());
        Assert.False(h.Engine.StartRecording());
        Assert.False(h.Engine.ToggleMacro("x"));
        h.Engine.StopClicker();
        h.Engine.StopMacro();
        h.Engine.StopRecording();
        h.Engine.StopAll();
        h.Engine.ClearError();
        Assert.Equal(1, h.Hook.DisposeCount);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Hook events after dispose are ignored.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Dispose_WhileHolding_ReleasesTargetKey()
    {
        var h = new EngineHarness();
        var trigger = new HotkeyBinding(HotkeyKind.Key, 0x78);
        var macro = TestConfigs.HoldMacro("hold", "Hold", InputTargetKind.Key, 0x46, 0x21, 100, 60, trigger);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        h.Hook.RaiseKeyDown(0x78, 0x43);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));

        h.Engine.Dispose();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x46, 0x21), h.Injector.Events[1]);
        Assert.True(h.Hook.Disposed);
        Assert.True(h.Time.Disposed);
    }

    [Fact]
    public void Dispose_WhileRecording_FinalizesWithEmergencyReason()
    {
        var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 1), hotkeys: TestConfigs.ControlHotkeys());
        Assert.True(h.Engine.StartRecording());
        h.Time.AdvanceToMs(3000);
        TestWait.Status(h, EngineActivity.Recording);
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());

        h.Engine.Dispose();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.Emergency, completed.Reason);
        Assert.Single(completed.Actions);
        Assert.Equal(MacroActionType.MouseWheel, completed.Actions[0].Type);
        Assert.True(h.Hook.Disposed);
    }

    [Fact]
    public void Configure_DeepCopiesInputs_AndChangesApplyToNextStart()
    {
        using var h = new EngineHarness();
        var clicker = TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2);
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Original",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 10) });
        h.Configure(clicker, new[] { macro }, TestConfigs.ControlHotkeys());

        // Mutating caller-owned objects after Configure must not affect the engine.
        clicker.RepeatCount = 99;
        clicker.IntervalMs = 5000;
        macro.Name = "Changed";
        macro.Actions.Clear();

        Assert.True(h.Engine.StartClicker());
        Assert.Equal(2, h.Engine.Status.TargetClicks);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // Reconfiguring while running applies to the next start, not the active run.
        h.Engine.Configure(
            TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 5),
            new[] { TestConfigs.RecordedMacro("m2", "Next", MacroPlaybackMode.Once, new[] { MacroAction.KeyPressAction(0x51, 0x10, 0, 10) }) },
            TestConfigs.ControlHotkeys());

        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Engine.Status.ClickCount);
        Assert.Null(h.Engine.Status.TargetClicks); // final status carries counts only
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));

        // Next start uses the new configuration (5 clicks).
        Assert.True(h.Engine.StartClicker());
        Assert.Equal(5, h.Engine.Status.TargetClicks);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        for (int i = 1; i <= 4; i++)
        {
            h.Time.AdvanceToMs(5000 + i * 100);
            int expected = 3 + i;
            TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == expected);
        }

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(5, h.Engine.Status.ClickCount);

        // Macro library was replaced too: old id is gone, new id plays.
        Assert.False(h.Engine.ToggleMacro("m1"));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("m2"));
        Assert.Equal("Next", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);
    }

    [Fact]
    public void StatusSnapshots_AreImmutable_AndTransitionsArePublishedInOrder()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2));

        Assert.True(h.Engine.StartClicker());
        var running = h.Engine.Status;
        Assert.Equal(EngineActivity.RunningClicker, running.Activity);
        Assert.True(running.IsActive);
        Assert.False(running.IsError);

        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Status(h, EngineActivity.Idle);

        // The earlier snapshot was not mutated by later transitions.
        Assert.Equal(EngineActivity.RunningClicker, running.Activity);
        Assert.Equal(0, running.ClickCount);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.False(h.Engine.Status.IsActive);

        var statuses = h.StatusSnapshot();
        Assert.Equal(EngineActivity.RunningClicker, statuses[0].Activity);
        Assert.Equal(EngineActivity.Idle, statuses[^1].Activity);
        Assert.Equal(2, statuses[^1].ClickCount);
    }
}
