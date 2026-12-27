using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>Workspace-scoped primary/capture hotkeys and global per-macro triggers.</summary>
public class WorkspaceRoutingTests
{
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;

    private static MacroDefinition TapMacro(string id, string name, int vk, int scan, double hold = 20, HotkeyBinding? trigger = null) =>
        TestConfigs.RecordedMacro(
            id,
            name,
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(vk, scan, 0, hold) },
            trigger: trigger);

    [Fact]
    public void DefaultWorkspace_IsAutoClicker_TriggersGlobal_PrimaryDrivesClicker_CaptureWorks()
    {
        using var h = new EngineHarness();
        var macro = TapMacro("m1", "Triggered", 0x58, 0x2D, 10, trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());

        // No SetActiveWorkspace call: default is AutoClicker. Macro triggers still work from this tab.
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Triggered", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        h.Injector.Clear();
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        h.Injector.Cursor = new CursorPoint(12, 34);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Single(h.CapturedPoints);
        Assert.Equal(new CursorPoint(12, 34), h.CapturedPoints[0].Position);

        // A macro trigger is ignored while another activity is active (exclusivity).
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Manual ToggleMacro is workspace-independent.
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Status(h, EngineActivity.Idle);
    }

    [Fact]
    public void MacroWorkspace_PrimaryPlaysSelectedRecordedMacro_AndIgnoresClickerAndCapture()
    {
        using var h = new EngineHarness();
        var once = TapMacro("once", "Once Macro", 0x41, 0x1E, hold: 20);
        var loop = TestConfigs.RecordedMacro(
            "loop",
            "Loop Macro",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
            loopGapMs: 50);
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { once, loop }, TestConfigs.ControlHotkeys());

        h.UseMacro("once");

        // Tap primary starts the selected Once macro; the clicker does not start; CapturePoint raises
        // a captured point in the Macro workspace so the app can route it to the selected mouse action.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Once Macro", h.Engine.Status.Detail);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Injector.Cursor = new CursorPoint(55, 66);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Single(h.CapturedPoints);
        Assert.Equal(new CursorPoint(55, 66), h.CapturedPoints[0].Position);
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        // Tapping primary again while the same macro is active stops it (ToggleMacro semantics) and releases the key.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        // Selected looping macro: primary tap starts, tap again stops mid-hold with the key released.
        h.Injector.Clear();
        h.Engine.SetActiveWorkspace(WorkspaceTool.Macro, "loop");
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Loop Macro", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.Time.AdvanceToMs(h.Time.NowMs + 20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));
    }

    [Fact]
    public void MacroWorkspace_TriggersActive_SelectedMacroPlaybackWorks_AndMissingSelectionIsNoOp()
    {
        using var h = new EngineHarness();
        var once = TapMacro("once", "Once", 0x41, 0x1E, 10, trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        var loop = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
            trigger: new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X2));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { once, loop }, TestConfigs.ControlHotkeys());
        h.UseMacro(); // no selected macro

        // Primary with no/missing selected macro is a no-op (never starts clicker or recording).
        int statusCount = h.StatusCount;
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Engine.SetActiveWorkspace(WorkspaceTool.Macro, "missing-id");
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);
        Assert.Empty(h.Injector.Events);

        // Triggers are active in the Macro workspace even when no macro is selected.
        h.Engine.SetActiveWorkspace(WorkspaceTool.Macro, null);
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Once", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        // Mouse X2 trigger toggles looping playback on/off (release of a non-HoldToRun trigger does nothing).
        h.Injector.Clear();
        h.Hook.RaiseMouseDown(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Loop", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Hook.RaiseMouseUp(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        h.Hook.RaiseMouseDown(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Hook.RaiseMouseUp(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
    }

    [Fact]
    public void NoneWorkspace_IgnoresPrimaryAndCapture_ButMacroTriggersAndControlHotkeysWork()
    {
        using var h = new EngineHarness();
        var loop = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { loop }, TestConfigs.ControlHotkeys());
        h.UseNone();

        // Primary and CapturePoint are ignored in None.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.CapturedPoints);
        Assert.Empty(h.Injector.Events);

        // Per-macro triggers are global and work in the None (Settings) workspace.
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Loop", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        // Stop Macro (F8) is global and stops the macro.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        // Record (F7) still works and records the workspace state independently.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Single(h.Recordings);

        // Stop Macro (F8) stops a manually started macro.
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        // Emergency Stop (Pause) stops a manually started clicker.
        h.Injector.Clear();
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Empty(h.CapturedPoints);
    }

    [Fact]
    public void GlobalMacroTriggers_WorkFromAutoClickerTab_AndHoldToRepeatStopsOnRelease()
    {
        using var h = new EngineHarness();
        var holdMacro = TestConfigs.HoldMacro(
            "hold",
            "Hold Repeat",
            InputTargetKind.Key,
            0x46,
            0x21,
            intervalMs: 100,
            holdMs: 40,
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(), new[] { holdMacro }, TestConfigs.ControlHotkeys());
        h.UseAutoClicker();

        // Hold-to-repeat can be triggered while the Auto Clicker tab is active.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        Assert.Equal("Hold Repeat", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.Time.AdvanceToMs(39);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        // Releasing the global trigger stops the hold even outside the Macro tab.
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void ConflictingMacroTrigger_WithPrimaryHotkey_PrimaryTakesPriority()
    {
        using var h = new EngineHarness();

        // Profile validation rejects this conflict, but if an invalid profile reaches the engine the
        // control/primary hotkey must win and must not also fire the macro.
        var conflicting = TapMacro("m1", "Conflicting", 0x58, 0x2D, 10, trigger: new HotkeyBinding(HotkeyKind.Key, HotkeyDefaults.VkF6));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { conflicting }, TestConfigs.ControlHotkeys());

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void SetActiveWorkspace_DoesNotStopActiveSessions_AndRoutingAppliesImmediately()
    {
        using var h = new EngineHarness();
        var loop = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
            loopGapMs: 500,
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { loop }, TestConfigs.ControlHotkeys());

        // Clicker started manually; switching workspaces does not stop it.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.UseNone();
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(1000);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        h.UseMacro();
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6); // selected null: no-op
        h.Hook.RaiseKeyTap(VkF9, ScanF9); // macro trigger ignored while clicker active (exclusivity)
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // Switching back to AutoClicker makes the primary drive the clicker again (toggle stop).
        h.UseAutoClicker();
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Macro started via its trigger keeps running across workspace switches, and the trigger
        // remains active on other tabs to toggle it off.
        h.Injector.Clear();
        h.UseMacro();
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.UseAutoClicker();
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        // Primary now targets the clicker, which is blocked by the active macro.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.UseNone();
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        // F8 is global and stops the macro.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
    }

    [Fact]
    public void MacroWorkspace_PrimaryOnSelectedHoldToRepeat_HoldsRepeatsAndStopsOnRelease()
    {
        using var h = new EngineHarness();
        var holdMacro = TestConfigs.HoldMacro(
            "hold",
            "Hold Repeat",
            InputTargetKind.Key,
            0x46,
            0x21,
            intervalMs: 100,
            holdMs: 40,
            trigger: null);
        h.Configure(TestConfigs.Clicker(), new[] { holdMacro }, TestConfigs.ControlHotkeys());
        h.UseMacro("hold");

        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        Assert.Equal("Hold Repeat", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x46, 0x21), h.Injector.Events[0]);

        // The primary key being held auto-repeats key downs: they must not restart/retrigger the hold.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.HoldToRepeat, h.Engine.Status.Activity);

        h.Time.AdvanceToMs(39);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(140);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

        // Releasing the primary key releases the target and returns to Idle.
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);
    }

    [Fact]
    public void SetActiveWorkspace_UnknownEnum_BehavesAsNone()
    {
        using var h = new EngineHarness();
        var macro = TapMacro("m1", "Triggered", 0x58, 0x2D, 10, trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());

        h.Engine.SetActiveWorkspace((WorkspaceTool)12345, "m1");

        // Primary and capture behave as None; global macro triggers still work.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.CapturedPoints);
        Assert.Empty(h.Injector.Events);

        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Triggered", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);
    }
}
