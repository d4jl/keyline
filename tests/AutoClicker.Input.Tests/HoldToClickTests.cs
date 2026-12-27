using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>Hold-to-click activation mode (ClickerActivationMode.Hold) for the global Start/Stop hotkey.</summary>
public class HoldToClickTests
{
    private const int VkF6 = HotkeyDefaults.VkF6;
    private const int ScanF6 = HotkeyDefaults.ScanF6;
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;

    private static HotkeySettings HotkeysWithStartStop(HotkeyBinding startStop)
    {
        var hotkeys = TestConfigs.ControlHotkeys();
        hotkeys.StartStopClicker = startStop;
        return hotkeys;
    }

    [Fact]
    public void HoldKeyTrigger_StartsOnDown_EmitsClicks_StopsAndReleasesOnKeyUp()
    {
        using var h = new EngineHarness();
        h.Configure(
            TestConfigs.Clicker(
                intervalMs: 200,
                repeat: RepeatMode.UntilStopped,
                holdMs: 60,
                activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.RunningClicker);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // Click 1: down at 0, held 60 ms, up at 60.
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(59);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(60);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);

        // Click 2: down at 200, held until 260.
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(199);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(230);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // Releasing the trigger mid-hold stops the clicker and releases the held button.
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal(2, h.Engine.Status.ClickCount);
        Assert.Null(h.Engine.Status.Message);

        var presses = h.Injector.Events.Where(e => e.Kind is FakeInputKind.MouseDown or FakeInputKind.MouseUp).ToList();
        Assert.Equal(4, presses.Count);
        Assert.Equal(FakeInputKind.MouseDown, presses[0].Kind);
        Assert.Equal(FakeInputKind.MouseUp, presses[1].Kind);
        Assert.Equal(FakeInputKind.MouseDown, presses[2].Kind);
        Assert.Equal(FakeInputKind.MouseUp, presses[3].Kind);

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldMouseTrigger_StartsOnMouseDown_StopsOnMouseUp()
    {
        using var h = new EngineHarness();
        var startStop = new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X1);
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped, activationMode: ClickerActivationMode.Hold),
            hotkeys: HotkeysWithStartStop(startStop));

        h.Hook.RaiseMouseDown(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.RunningClicker);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // Releasing the mouse trigger stops the clicker.
        h.Hook.RaiseMouseUp(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Engine.Status.ClickCount);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(10);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldTrigger_RequiresExactModifiersOnPress_ReleaseIgnoresModifierOrder_AndAutoRepeatIsIgnored()
    {
        using var h = new EngineHarness();
        var startStop = new HotkeyBinding(
            HotkeyKind.Key,
            VkF6,
            HotkeyModifiers.Control | HotkeyModifiers.Shift);
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.FixedCount, repeatCount: 5, activationMode: ClickerActivationMode.Hold),
            hotkeys: HotkeysWithStartStop(startStop));

        // Missing Shift, missing Ctrl, or an extra modifier must not start in Hold mode.
        h.Hook.RaiseKeyTap(VkF6, ScanF6);
        h.Hook.RaiseKeyDown(0xA0);
        h.Hook.RaiseKeyTap(VkF6, ScanF6);
        h.Hook.RaiseKeyUp(0xA0);
        h.Hook.RaiseKeyDown(0xA2);
        h.Hook.RaiseKeyTap(VkF6, ScanF6);
        h.Hook.RaiseKeyUp(0xA2);
        h.Hook.RaiseKeyDown(0xA2);
        h.Hook.RaiseKeyDown(0xA0);
        h.Hook.RaiseKeyDown(0xA4);
        h.Hook.RaiseKeyTap(VkF6, ScanF6);
        h.Hook.RaiseKeyUp(0xA4);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Injector.Events);

        // Exact Ctrl+Shift+F6 starts on key down.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // Auto-repeat key down of the held trigger must not restart, retrigger, or stop anything.
        int statusCount = h.StatusCount;
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);

        // Releasing modifiers before the trigger key must not stop the held clicker.
        h.Hook.RaiseKeyUp(0xA2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(0xA0);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // Releasing the trigger key stops it.
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void HoldTrigger_ReleaseDuringCountdown_CancelsToIdle_WithNoClicks()
    {
        using var h = new EngineHarness();
        h.Configure(
            TestConfigs.Clicker(
                intervalMs: 100,
                repeat: RepeatMode.FixedCount,
                repeatCount: 3,
                delaySeconds: 2,
                activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.CountdownClicker, h.Engine.Status.Activity);

        h.Time.AdvanceToMs(500);
        Assert.Equal(EngineActivity.CountdownClicker, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));

        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(0, h.Engine.Status.ClickCount);

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(10);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldTrigger_ReleaseAfterFixedCountCompletes_DoesNothing_AndRepressWorks()
    {
        using var h = new EngineHarness();
        h.Configure(
            TestConfigs.Clicker(
                intervalMs: 100,
                repeat: RepeatMode.FixedCount,
                repeatCount: 2,
                activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);

        // The held run completes on its own while the trigger is still physically down.
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Engine.Status.ClickCount);
        int statusCount = h.StatusCount;
        int eventCount = h.Injector.Events.Count;

        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);
        Assert.Equal(eventCount, h.Injector.Events.Count);

        // A fresh press starts a new run.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void HoldMode_UIStartsAndTogglesAreUnaffected_AndHotkeyStillToggleStopsAnActiveClicker()
    {
        using var h = new EngineHarness();
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped, activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        // UI start is a plain start (no hold latch).
        Assert.True(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // Pressing the hotkey while the clicker is already active keeps toggle-stop behavior.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // Releasing the key after toggle-stop does nothing.
        int statusCount = h.StatusCount;
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(statusCount, h.StatusCount);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // UI ToggleClicker still starts and stops plainly in Hold mode.
        Assert.True(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        Assert.False(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // UI StopClicker clears the hold latch: releasing the trigger afterwards is a no-op.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        statusCount = h.StatusCount;
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(statusCount, h.StatusCount);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldTrigger_IgnoredWhileAnotherActivityIsActive()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Wait Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.WaitAction(500) });
        var holdMacro = TestConfigs.HoldMacro(
            "hold",
            "Repeater",
            InputTargetKind.Key,
            0x46,
            0x21,
            intervalMs: 100,
            holdMs: 40,
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(
            TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.UntilStopped, activationMode: ClickerActivationMode.Hold),
            new[] { macro, holdMacro },
            TestConfigs.ControlHotkeys());

        // Macro playback active.
        Assert.True(h.Engine.ToggleMacro("m1"));
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Recording active (starts immediately): the primary hotkey is ignored.
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Hold-to-repeat active (started from its trigger in the Macro workspace); switch back to
        // AutoClicker without stopping it, then press the Hold clicker primary: ignored.
        h.UseMacro();
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.UseAutoClicker();
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.HoldToRepeat, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.HoldToRepeat, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldTrigger_InvalidConfig_YieldsError_AndDoesNotLatch()
    {
        using var h = new EngineHarness();

        // Invalid clicker interval (Core validator error).
        h.Configure(
            TestConfigs.Clicker(intervalMs: 0, repeat: RepeatMode.FixedCount, repeatCount: 1, activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);

        // Releasing the trigger after a failed start leaves the error untouched (nothing latched).
        int statusCount = h.StatusCount;
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);

        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Invalid HoldMs also fails validation and does not latch.
        h.Configure(
            TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 1, holdMs: -5, activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        h.Engine.ClearError();

        // With a valid config the next press starts normally.
        h.Configure(
            TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2, activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void HoldMode_StopAll_Suspension_AndDispose_ClearHoldState_SafetyReleaseStillStops()
    {
        using var h = new EngineHarness();
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped, activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        // StopAll clears the hold latch.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Engine.StopAll();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        int statusCount = h.StatusCount;
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);

        // Suspended: Hold-mode press is ignored.
        h.Engine.IsHotkeySuspended = true;
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Engine.IsHotkeySuspended = false;

        // Safety: if hotkeys become suspended while the trigger is held, release still stops the clicker.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        h.Engine.IsHotkeySuspended = true;
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseUp));
        h.Engine.IsHotkeySuspended = false;
    }

    [Fact]
    public void HoldMode_ReleaseAfterUiStop_DoesNotStopUnrelatedActivity()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Wait Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.WaitAction(500) });
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped, activationMode: ClickerActivationMode.Hold),
            new[] { macro },
            TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // UI stops the clicker while the trigger is still physically held; hold latch is cleared.
        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Another activity starts, then the old trigger key is released: it must not stop the macro.
        Assert.True(h.Engine.ToggleMacro("m1"));
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));

        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldMode_DisposeWhileHeld_ReleasesButtonAndStops()
    {
        var h = new EngineHarness();
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped, holdMs: 100, activationMode: ClickerActivationMode.Hold),
            hotkeys: TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(20);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));

        h.Engine.Dispose();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.True(h.Hook.Disposed);
        Assert.True(h.Time.Disposed);

        // Releasing the trigger after Dispose is harmless.
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        h.Time.AdvanceToMs(500);
        Thread.Sleep(10);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }
}
