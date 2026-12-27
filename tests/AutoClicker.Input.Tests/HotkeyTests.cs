using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class HotkeyTests
{
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;

    [Fact]
    public void StartStopClicker_RequiresExactModifiers_AndIgnoresKeyAutoRepeat()
    {
        using var h = new EngineHarness();
        var hotkeys = TestConfigs.ControlHotkeys();
        hotkeys.StartStopClicker = new HotkeyBinding(
            HotkeyKind.Key,
            HotkeyDefaults.VkF6,
            HotkeyModifiers.Control | HotkeyModifiers.Shift);
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), hotkeys: hotkeys);

        // Plain F6, Shift+F6, Ctrl+F6 do not match Ctrl+Shift+F6.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyDown(0xA0);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyUp(0xA0);
        h.Hook.RaiseKeyDown(0xA2);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyUp(0xA2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Ctrl+Alt+Shift+F6 has an extra modifier and must not match either.
        h.Hook.RaiseKeyDown(0xA2);
        h.Hook.RaiseKeyDown(0xA0);
        h.Hook.RaiseKeyDown(0xA4);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(0xA4);

        // Exact Ctrl+Shift+F6 starts.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // Auto-repeat key down for the held F6 must not toggle the clicker off.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // Release F6, then press exact hotkey again to stop.
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyUp(0xA0);
        h.Hook.RaiseKeyUp(0xA2);
        h.Engine.WaitForInputDrain();
    }

    [Fact]
    public void MouseButtonHotkeys_SupportX1AndX2()
    {
        using var h = new EngineHarness();
        var hotkeys = TestConfigs.ControlHotkeys();
        hotkeys.StartStopClicker = new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X1);
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), hotkeys: hotkeys);

        h.Hook.RaiseMouseDown(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Hook.RaiseMouseUp(MouseButtonKind.X1);
        h.Hook.RaiseMouseDown(MouseButtonKind.X1);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        h.Hook.RaiseMouseUp(MouseButtonKind.X1);

        // X2 is not bound.
        h.Hook.RaiseMouseTap(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void CapturePoint_WorksIdleAndWhileClickingAndDuringMacro_NotWhileRecording()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Long",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.WaitAction(500) });
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());

        // Idle.
        h.Injector.Cursor = new CursorPoint(321, 654);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Single(h.CapturedPoints);
        Assert.Equal(new CursorPoint(321, 654), h.CapturedPoints[0].Position);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // While the clicker is running.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Injector.Cursor = new CursorPoint(-40, 900);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(2, h.CapturedPoints.Count);
        Assert.Equal(new CursorPoint(-40, 900), h.CapturedPoints[1].Position);
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // While a macro is running.
        Assert.False(h.Engine.ToggleMacro("m1")); // ignored while clicker is active
        h.Engine.StopClicker();
        Assert.True(h.Engine.ToggleMacro("m1"));
        h.Injector.Cursor = new CursorPoint(5, 6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(3, h.CapturedPoints.Count);
        Assert.Equal(new CursorPoint(5, 6), h.CapturedPoints[2].Position);
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Engine.StopMacro();

        // Not while recording (or during the recording countdown).
        Assert.True(h.Engine.StartRecording());
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(3, h.CapturedPoints.Count);
        h.Time.AdvanceToMs(3000);
        TestWait.Status(h, EngineActivity.Recording);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(3, h.CapturedPoints.Count);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void RecordHotkey_StartsAndStopsRecordingImmediately_AnyWorkspace_AndEmergencyStopStopsAll()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), hotkeys: TestConfigs.ControlHotkeys());

        // F7 from Idle starts recording immediately (no countdown).
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // F7 again stops immediately with reason User: an empty recording completes with empty actions.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var empty = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, empty.Reason);
        Assert.Empty(empty.Actions);

        // F7 works from the Macro workspace too (control hotkey is global).
        h.UseMacro();
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Hook.RaiseKeyTap(0x41, 0x1E);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Recordings.Count);
        var completed = h.Recordings[1];
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Single(completed.Actions);
        Assert.Equal(MacroActionType.KeyPress, completed.Actions[0].Type);
        Assert.Equal(0x41, completed.Actions[0].Code);

        // ... and from the None (Settings) workspace.
        h.UseNone();
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(3, h.Recordings.Count);

        // Emergency Stop (Pause) stops a clicker (manual start is workspace-independent).
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void HotkeysIgnoredWhileSuspended_ResumeWorks()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Tap",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());

        h.Engine.IsHotkeySuspended = true;
        Assert.True(h.Engine.IsHotkeySuspended);

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());

        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.CapturedPoints);
        Assert.Empty(h.Recordings);
        Assert.Empty(h.Injector.Events);

        h.Engine.IsHotkeySuspended = false;
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void MacroTriggers_TogglePlayback_IgnoreAutoRepeat_AndAreIgnoredDuringOtherActivities()
    {
        using var h = new EngineHarness();
        var once = TestConfigs.RecordedMacro(
            "once",
            "Once",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 50) },
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        var loop = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x51, 0x10, 0, 50) },
            trigger: new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X2));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { once, loop }, TestConfigs.ControlHotkeys());
        h.UseMacro(); // per-macro triggers work in every workspace

        // Tap trigger starts once; key auto-repeat while held must not stop it.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Once", h.Engine.Status.Detail);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Hook.RaiseKeyDown(VkF9, ScanF9); // auto-repeat
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();

        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        // Mouse X2 trigger toggles looping playback on and off.
        h.Injector.Clear();
        h.Hook.RaiseMouseDown(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Loop", h.Engine.Status.Detail);
        h.Hook.RaiseMouseUp(MouseButtonKind.X2);
        h.Engine.WaitForInputDrain();
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.Hook.RaiseMouseDown(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Hook.RaiseMouseUp(MouseButtonKind.X2);
        h.Engine.WaitForInputDrain();

        // Trigger for 'once' is ignored while the clicker is active.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // Stop Macro (F8) is ignored while the clicker is active.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // F6 (Start/Stop Clicker) is ignored while a macro is playing.
        h.Engine.StopClicker();
        h.Injector.Clear();
        h.Hook.RaiseMouseDown(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Hook.RaiseMouseUp(MouseButtonKind.X2);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        // F8 stops the macro.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
    }

    [Fact]
    public void PrimaryHotkey_TakesPrecedenceOverConflictingMacroTrigger_WithoutDoubleFiring()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Conflict",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 10) },
            trigger: HotkeyDefaults.F6);
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("m1");

        // F6 is both the primary hotkey and (invalidly) the macro trigger: the primary wins and
        // drives the selected macro once; the trigger must not double-fire.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Conflict", h.Engine.Status.Detail);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));

        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
    }
}
