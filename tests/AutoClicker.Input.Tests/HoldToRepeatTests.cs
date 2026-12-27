using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class HoldToRepeatTests
{
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;
    private const int VkF = 0x46;
    private const int ScanF = 0x21;

    private static HotkeyBinding TriggerF9 => new(HotkeyKind.Key, VkF9);

    [Fact]
    public void HoldingTrigger_EmitsTargetAtInterval_AndReleasingStopsWithNothingHeld()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.HoldMacro("hold", "Repeater", InputTargetKind.Key, VkF, ScanF, intervalMs: 100, holdMs: 40, TriggerF9);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        Assert.Equal("Repeater", h.Engine.Status.Detail);

        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, VkF, ScanF), h.Injector.Events[0]);

        // Auto-repeat key down of the trigger must not restart or disturb the hold.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.HoldToRepeat, h.Engine.Status.Activity);

        // Held 40 ms then released.
        h.Time.AdvanceToMs(39);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, VkF, ScanF), h.Injector.Events[1]);

        // Nothing at 99 ms; second press at 100 ms.
        h.Time.AdvanceToMs(99);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(140);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

        // Releasing the trigger stops immediately even while the worker is parked on the next tick.
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));
    }

    [Fact]
    public void ReleasingTrigger_MidHold_ReleasesTargetKey()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.HoldMacro("hold", "Repeater", InputTargetKind.Key, VkF, ScanF, intervalMs: 100, holdMs: 60, TriggerF9);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));

        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, VkF, ScanF), h.Injector.Events[1]);

        h.Time.AdvanceToMs(500);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void StopMacro_And_F8Hotkey_And_EmergencyStop_StopHoldAndReleaseTarget()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.HoldMacro("hold", "Repeater", InputTargetKind.Key, VkF, ScanF, intervalMs: 100, holdMs: 60, TriggerF9);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        // UI StopMacro mid-hold.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();

        // F8 (Stop Macro hotkey) mid-hold.
        h.Injector.Clear();
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();

        // Pause (Emergency Stop) mid-hold.
        h.Injector.Clear();
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(220);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void MouseTriggerWithModifier_RequiresExactModifiers_AndSupportsMouseTarget()
    {
        using var h = new EngineHarness();
        var trigger = new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X1, HotkeyModifiers.Control);
        var macro = TestConfigs.HoldMacro(
            "hold",
            "Mouse Hold",
            InputTargetKind.MouseButton,
            (int)MouseButtonKind.Right,
            0,
            intervalMs: 100,
            holdMs: 30,
            trigger);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        // Without Ctrl the trigger must not fire (exact modifier match).
        h.Hook.RaiseMouseDown(MouseButtonKind.X1);
        h.Hook.RaiseMouseUp(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Injector.Events);

        // Shift+X1 also does not match Ctrl+X1.
        h.Hook.RaiseKeyDown(0xA0);
        h.Hook.RaiseMouseDown(MouseButtonKind.X1);
        h.Hook.RaiseMouseUp(MouseButtonKind.X1);
        h.Hook.RaiseKeyUp(0xA0);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Injector.Events);

        // Ctrl + X1 starts; target is the right mouse button.
        h.Hook.RaiseKeyDown(0xA2);
        h.Hook.RaiseMouseDown(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        Assert.Equal("Mouse Hold", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.Equal((int)MouseButtonKind.Right, h.Injector.Events[0].Code);

        h.Time.AdvanceToMs(30);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);

        h.Hook.RaiseMouseUp(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.All(h.Injector.Events, e => Assert.Equal((int)MouseButtonKind.Right, e.Code));
    }

    [Fact]
    public void KeyTriggerWithModifier_StartsOnExactMatch_AndStopsOnTriggerRelease()
    {
        using var h = new EngineHarness();
        var trigger = new HotkeyBinding(HotkeyKind.Key, VkF9, HotkeyModifiers.Control);
        var macro = TestConfigs.HoldMacro("hold", "Ctrl Hold", InputTargetKind.Key, VkF, ScanF, 100, 20, trigger);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        // F9 without Ctrl does nothing.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Injector.Events);

        // Ctrl+F9 starts.
        h.Hook.RaiseKeyDown(0xA2);
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        // Auto-repeat of F9 is ignored.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        Assert.Equal(EngineActivity.HoldToRepeat, h.Engine.Status.Activity);

        // Releasing F9 (even before Ctrl) stops the hold.
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        h.Hook.RaiseKeyUp(0xA2);
        h.Engine.WaitForInputDrain();
    }

    [Fact]
    public void InvalidHoldMacro_SetsError_OnTrigger()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.HoldMacro("bad", "Bad Hold", InputTargetKind.Key, VkF, ScanF, intervalMs: 100, holdMs: 100, TriggerF9);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();

        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldTrigger_IgnoredWhileAnotherActivityIsActive()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.HoldMacro("hold", "Repeater", InputTargetKind.Key, VkF, ScanF, 100, 40, TriggerF9);
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));

        h.Engine.StopAll();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();

        // The trigger was held while the clicker ran; it was never started, and releasing it does nothing.
        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldTrigger_SkipsMissedTicks_InsteadOfBursting()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.HoldMacro("hold", "Slow", InputTargetKind.Key, VkF, ScanF, 100, 40, TriggerF9);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro();

        // Simulate a slow target press that takes 250 ms.
        h.Injector.AfterInject = e =>
        {
            if (e.Kind == FakeInputKind.KeyUp)
            {
                h.Time.AdvanceBy(250);
            }
        };

        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1); // up at 40 ms, fake time then jumps to 290 ms
        h.Time.WaitUntilParked(); // wait for the worker to schedule the next tick at 300 ms

        // Next tick is 300 ms; ticks at 100/200 are skipped.
        h.Time.AdvanceToMs(299);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(300);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);

        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));
    }
}
