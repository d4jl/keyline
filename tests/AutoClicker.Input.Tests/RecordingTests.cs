using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class RecordingTests
{
    private const int VkA = 0x41;
    private const int ScanA = 0x1E;
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;

    private static EngineHarness CreateWithTriggerMacro()
    {
        var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Triggered",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x58, 0x2D, 0, 10) },
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());
        return h;
    }

    [Fact]
    public void Recording_StartsImmediately_TrimsLeadingIdle_CapturesAndExcludesControlTriggerAndInjectedEvents()
    {
        using var h = CreateWithTriggerMacro();

        // Injected events never trigger hotkeys.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6, injected: true);
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6, injected: true);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7, injected: true);
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7, injected: true);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Recordings);

        // StartRecording transitions to Recording immediately, before any time passes.
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Detail);
        Assert.Equal("status:Recording", h.EventOrder[^1]);

        // Leading idle: no input captured yet, so no progress is raised.
        h.Time.AdvanceToMs(500);
        Thread.Sleep(10);
        Assert.Equal(0, h.ProgressCount);

        // Excluded/control keys during leading idle do nothing, are not recorded, and do not start the timeline.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        h.Hook.RaiseInjectedKeyTap(0x42, 0x30);
        h.Hook.RaiseInjectedMouseTap(MouseButtonKind.Left);
        h.Hook.RaiseWheel(120, injected: true);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Equal(0, h.ProgressCount);
        Assert.Empty(h.CapturedPoints);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));

        // First physical input at raw 500 ms: progress is raised immediately, with normalized action delay 0
        // and REC timer elapsed = raw time since StartRecording (500 ms, not trimmed).
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == 1, because: "first progress must be raised immediately on first input");
        Assert.Equal(500, h.Time.NowMs, 3); // no clock advance was needed
        var first = h.ProgressSnapshot()[0];
        Assert.Equal(500, first.ElapsedMs, 3);
        Assert.Equal(1, first.RawEventCount);
        var firstAction = Assert.Single(first.Actions);
        Assert.Equal(MacroActionType.KeyPress, firstAction.Type);
        Assert.Equal(VkA, firstAction.Code);
        Assert.Equal(ScanA, firstAction.ScanCode);
        Assert.Equal(0, firstAction.DelayBeforeMs, 3);
        Assert.Equal(1, firstAction.HoldMs, 3); // initial hold of a held key

        // Held key grows at the throttle boundary (raw 600, normalized now 100).
        h.Time.AdvanceToMs(600);
        TestWait.Until(() => h.ProgressCount >= 2);
        var heldProgress = h.ProgressSnapshot()[^1];
        Assert.Equal(600, heldProgress.ElapsedMs, 3);
        Assert.Equal(1, heldProgress.RawEventCount);
        var heldAction = Assert.Single(heldProgress.Actions);
        Assert.Equal(MacroActionType.KeyPress, heldAction.Type);
        Assert.Equal(VkA, heldAction.Code);
        Assert.Equal(0, heldAction.DelayBeforeMs, 3);
        Assert.Equal(100, heldAction.HoldMs, 3);

        // Release A at normalized 100.
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());

        // Physical mouse left press at normalized 300 (raw 800), release at normalized 400 (raw 900).
        h.Time.AdvanceToMs(800);
        h.Hook.RaiseMouseDown(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(900);
        h.Hook.RaiseMouseUp(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());

        // Wheel at normalized 500 (raw 1000).
        h.Time.AdvanceToMs(1000);
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());

        // Physical F7 (Record hotkey) stops recording with reason User at raw 1000 ms.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());

        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);

        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(1000, completed.DurationMs, 3); // raw time since recording start

        var actions = completed.Actions;
        Assert.Equal(3, actions.Count);

        Assert.Equal(MacroActionType.KeyPress, actions[0].Type);
        Assert.Equal(VkA, actions[0].Code);
        Assert.Equal(ScanA, actions[0].ScanCode);
        Assert.Equal(0, actions[0].DelayBeforeMs, 3);
        Assert.Equal(100, actions[0].HoldMs, 3);

        Assert.Equal(MacroActionType.MouseButtonPress, actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, actions[1].Code);
        Assert.Equal(200, actions[1].DelayBeforeMs, 3);
        Assert.Equal(100, actions[1].HoldMs, 3);

        Assert.Equal(MacroActionType.MouseWheel, actions[2].Type);
        Assert.Equal(120, actions[2].WheelDelta);
        Assert.Equal(100, actions[2].DelayBeforeMs, 3);

        // No excluded key/button and no injected input appears in the final actions.
        var excludedCodes = new HashSet<int>
        {
            HotkeyDefaults.VkF5,
            HotkeyDefaults.VkF6,
            HotkeyDefaults.VkF7,
            HotkeyDefaults.VkF8,
            HotkeyDefaults.VkPause,
            VkF9,
            0x42,
        };
        Assert.DoesNotContain(actions, a => a.Type == MacroActionType.KeyPress && excludedCodes.Contains(a.Code));
        Assert.DoesNotContain(actions, a => a.Type == MacroActionType.MouseWheel && a.WheelDelta != 120);

        // Event order: StatusChanged(Recording) -> progress* -> Idle status -> RecordingCompleted.
        var order = h.EventOrder;
        Assert.Equal("status:Recording", order[0]);
        Assert.Equal("status:Idle", order[^2]);
        Assert.Equal("recordingCompleted:User", order[^1]);
        Assert.True(order.Count(e => e == "progress") >= 2);
        int idleIndex = order.Count - 2;
        Assert.DoesNotContain("progress", order.Skip(idleIndex));
        Assert.All(h.ProgressSnapshot(), p => Assert.True(p.ElapsedMs <= 1000.0001));

        // No progress after completion; further events are ignored.
        int progressAtStop = h.ProgressCount;
        h.Time.AdvanceToMs(3000);
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());
        Thread.Sleep(15);
        Assert.Single(h.Recordings);
        Assert.Equal(progressAtStop, h.ProgressCount);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Recording_ExcludedKeyHeldAcrossOtherEvents_UpAndDownAreBothIgnored()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // Hold excluded Start/Stop (F6) and excluded macro trigger (F9), tap A, release both.
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(50);
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        var action = Assert.Single(completed.Actions);
        Assert.Equal(MacroActionType.KeyPress, action.Type);
        Assert.Equal(VkA, action.Code);
        Assert.Equal(0, action.DelayBeforeMs, 3); // first captured input trims the preceding excluded presses
        Assert.Equal(100, action.HoldMs, 3);
    }

    [Fact]
    public void Recording_AutoStops_AtMaxEvents_WithLimitReason()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        for (int i = 0; i < RecordingLimits.MaxEvents - 1; i++)
        {
            h.Hook.RaiseWheel(120);
        }

        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Empty(h.Recordings);

        h.Hook.RaiseWheel(120); // 10,000th raw event
        Assert.True(h.Engine.WaitForInputDrain());

        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.Limit, completed.Reason);
        Assert.Equal(RecordingLimits.MaxEvents, completed.Actions.Count);
        Assert.All(completed.Actions, a =>
        {
            Assert.Equal(MacroActionType.MouseWheel, a.Type);
            Assert.Equal(120, a.WheelDelta);
            Assert.Equal(0, a.DelayBeforeMs, 3);
        });

        // Ordering: Idle status before RecordingCompleted, then no progress after completion.
        var order = h.EventOrder;
        Assert.Equal("status:Idle", order[^2]);
        Assert.Equal("recordingCompleted:Limit", order[^1]);
        int progressAtStop = h.ProgressCount;
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(500);
        Thread.Sleep(15);
        Assert.Single(h.Recordings);
        Assert.Equal(progressAtStop, h.ProgressCount);
    }

    [Fact]
    public void Recording_AutoStops_AtMaxDuration_WithLimitReason_AndEmptyActionsStillRaise()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        h.Time.AdvanceToMs(RecordingLimits.MaxDurationMs);
        TestWait.Until(() => h.Recordings.Count == 1);
        TestWait.Status(h, EngineActivity.Idle);

        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.Limit, completed.Reason);
        Assert.Equal(RecordingLimits.MaxDurationMs, completed.DurationMs, 3);
        Assert.Empty(completed.Actions);
        Assert.Equal(0, h.ProgressCount); // no input ever captured -> no progress
        Assert.Equal("status:Idle", h.EventOrder[^2]);
        Assert.Equal("recordingCompleted:Limit", h.EventOrder[^1]);
    }

    [Fact]
    public void Recording_StartWhileRecordingReturnsFalse_StopWhenNotRecordingIsNoOp()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.False(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Empty(completed.Actions);

        // Stopping again when not recording does nothing and raises nothing.
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Single(h.Recordings);
    }

    [Fact]
    public void Recording_EmergencyStop_StopsWithEmergencyReason_AndExcludesPause()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(120);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Hook.RaiseKeyUp(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
        Assert.True(h.Engine.WaitForInputDrain());

        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.Emergency, completed.Reason);
        Assert.Equal(120, completed.DurationMs, 3);
        var action = Assert.Single(completed.Actions);
        Assert.Equal(MacroActionType.KeyPress, action.Type);
        Assert.Equal(VkA, action.Code);
        Assert.Equal(0, action.DelayBeforeMs, 3);
        Assert.Equal(100, action.HoldMs, 3);
        Assert.Equal("status:Idle", h.EventOrder[^2]);
        Assert.Equal("recordingCompleted:Emergency", h.EventOrder[^1]);
    }

    [Fact]
    public void Recording_EmptyRecording_StopRaisesCompletedOnceWithEmptyActions()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(500);

        h.Engine.StopRecording(); // synchronous finalize
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal("status:Idle", h.EventOrder[^2]);
        Assert.Equal("recordingCompleted:User", h.EventOrder[^1]);
        Assert.Equal(0, h.ProgressCount);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(500, completed.DurationMs, 3);
        Assert.Empty(completed.Actions);

        // Calling StopRecording again does nothing and raises nothing.
        h.Engine.StopRecording();
        Assert.Single(h.Recordings);
    }

    [Fact]
    public void Recording_Exclusivity_WithClickerAndMacros()
    {
        using var h = CreateWithTriggerMacro();

        // Clicker active -> recording rejected.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.False(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Engine.StopClicker();

        // Macro active -> recording rejected.
        h.UseMacro();
        h.Injector.Clear();
        h.Hook.RaiseKeyDown(VkF9, ScanF9); // trigger plays the macro once
        h.Engine.WaitForInputDrain();
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.False(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Engine.StopMacro();
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        h.Engine.WaitForInputDrain();
        h.Injector.Clear();

        // Recording active -> clicker and macro starts are rejected.
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.False(h.Engine.StartClicker());
        Assert.False(h.Engine.ToggleClicker());
        Assert.False(h.Engine.ToggleMacro("m1"));
        Assert.False(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // The macro trigger (F9) and Stop Macro (F8) are ignored while recording.
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));

        // StopMacro and StopClicker do not affect recording.
        h.Engine.StopMacro();
        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Single(h.Recordings);
    }
}
