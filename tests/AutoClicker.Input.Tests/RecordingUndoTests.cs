using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>RemoveLastRecordedAction: undoing the last completed captured action with re-normalization and live snapshots.</summary>
public class RecordingUndoTests
{
    private const int VkA = 0x41;
    private const int ScanA = 0x1E;
    private const int VkB = 0x42;
    private const int ScanB = 0x30;
    private const int VkC = 0x43;
    private const int ScanC = 0x2E;

    private static RecordingProgressEventArgs LastProgress(EngineHarness h) => h.ProgressSnapshot()[^1];

    private static EngineHarness CreateHarness()
    {
        var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), hotkeys: TestConfigs.ControlHotkeys());
        return h;
    }

    [Fact]
    public void Undo_RemovesLastWheel_ThenPairs_UntilEmpty_WithImmediateProgressSnapshots()
    {
        using var h = CreateHarness();
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // A 0..100, Left mouse 200..250, wheel 120 at 300, wheel -120 at 400.
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseMouseDown(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(250);
        h.Hook.RaiseMouseUp(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(300);
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(400);
        h.Hook.RaiseWheel(-120);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(500);

        // Let the periodic snapshot at 500 ms land (all six events); the worker is then parked until 600 ms.
        TestWait.Until(() => LastProgress(h).RawEventCount == 6 && Math.Abs(LastProgress(h).ElapsedMs - 500) < 0.01);
        Thread.Sleep(5);
        Assert.Empty(h.Recordings);

        // Undo 1: remove the last wheel (-120) -> immediate snapshot, bypassing the throttle.
        int before = h.ProgressCount;
        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(before + 1, h.ProgressCount);
        var p1 = LastProgress(h);
        Assert.Equal(500, p1.ElapsedMs, 3);
        Assert.Equal(5, p1.RawEventCount);
        Assert.Equal(3, p1.Actions.Count);
        Assert.Equal(MacroActionType.KeyPress, p1.Actions[0].Type);
        Assert.Equal(VkA, p1.Actions[0].Code);
        Assert.Equal(0, p1.Actions[0].DelayBeforeMs, 3);
        Assert.Equal(100, p1.Actions[0].HoldMs, 3);
        Assert.Equal(MacroActionType.MouseButtonPress, p1.Actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, p1.Actions[1].Code);
        Assert.Equal(100, p1.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(50, p1.Actions[1].HoldMs, 3);
        Assert.Equal(MacroActionType.MouseWheel, p1.Actions[2].Type);
        Assert.Equal(120, p1.Actions[2].WheelDelta);
        Assert.Equal(50, p1.Actions[2].DelayBeforeMs, 3);
        Assert.Empty(h.Recordings);

        // Undo 2: remove the remaining wheel (120).
        before = h.ProgressCount;
        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(before + 1, h.ProgressCount);
        var p2 = LastProgress(h);
        Assert.Equal(500, p2.ElapsedMs, 3);
        Assert.Equal(4, p2.RawEventCount);
        Assert.Equal(2, p2.Actions.Count);
        Assert.Equal(MacroActionType.KeyPress, p2.Actions[0].Type);
        Assert.Equal(MacroActionType.MouseButtonPress, p2.Actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, p2.Actions[1].Code);
        Assert.Equal(100, p2.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(50, p2.Actions[1].HoldMs, 3);

        // Undo 3: remove the Left mouse pair.
        before = h.ProgressCount;
        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(before + 1, h.ProgressCount);
        var p3 = LastProgress(h);
        Assert.Equal(500, p3.ElapsedMs, 3);
        Assert.Equal(2, p3.RawEventCount);
        var onlyA = Assert.Single(p3.Actions);
        Assert.Equal(MacroActionType.KeyPress, onlyA.Type);
        Assert.Equal(VkA, onlyA.Code);
        Assert.Equal(0, onlyA.DelayBeforeMs, 3);
        Assert.Equal(100, onlyA.HoldMs, 3);

        // Undo 4: remove the A key pair -> empty draft still emits an empty snapshot.
        before = h.ProgressCount;
        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(before + 1, h.ProgressCount);
        var p4 = LastProgress(h);
        Assert.Equal(500, p4.ElapsedMs, 3);
        Assert.Equal(0, p4.RawEventCount);
        Assert.Empty(p4.Actions);
        Assert.Empty(h.Recordings);

        // Undo with nothing left returns false and emits nothing.
        before = h.ProgressCount;
        Assert.False(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(before, h.ProgressCount);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Empty(completed.Actions);
        Assert.Equal(500, completed.DurationMs, 3);
        Assert.False(h.Engine.RemoveLastRecordedAction());
    }

    [Fact]
    public void Undo_ReturnsFalse_WhenNotRecording_OrWhenNoEvents()
    {
        using var h = CreateHarness();

        // Idle.
        Assert.False(h.Engine.RemoveLastRecordedAction());

        // Pre-roll countdown is not Recording.
        h.Engine.SetRecordingPreRoll(1);
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.False(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(0, h.ProgressCount);

        // Recording with no captured events.
        h.Time.AdvanceToMs(1000);
        TestWait.Status(h, EngineActivity.Recording);
        Assert.False(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(0, h.ProgressCount);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Clicker running.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.False(h.Engine.RemoveLastRecordedAction());
        h.Engine.StopClicker();

        // Macro playing.
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Slow",
            MacroPlaybackMode.Once,
            new[] { MacroAction.WaitAction(500) });
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());
        Assert.True(h.Engine.ToggleMacro("m1"));
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.False(h.Engine.RemoveLastRecordedAction());
        h.Engine.StopMacro();

        // Error state.
        h.Configure(TestConfigs.Clicker(intervalMs: 0, repeat: RepeatMode.FixedCount, repeatCount: 1), new[] { macro }, TestConfigs.ControlHotkeys());
        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(h.Engine.RemoveLastRecordedAction());
        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Undo_ReturnsFalse_WhileCapturedInputHeld_InconsistentStreamFails_ExcludedKeysDoNotBlock()
    {
        using var h = CreateHarness();
        Assert.True(h.Engine.StartRecording());

        // Pending captured key down blocks undo; nothing changes and no progress is emitted.
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == 1);
        Thread.Sleep(5);
        int progressBefore = h.ProgressCount;
        Assert.False(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(progressBefore, h.ProgressCount);

        // Complete A, then hold an excluded control key (F6): it is not in the captured buffer and must not block undo.
        h.Time.AdvanceToMs(50);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        h.Hook.RaiseKeyDown(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6); // excluded Start/Stop key
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(0, LastProgress(h).RawEventCount);
        Assert.Empty(LastProgress(h).Actions);

        h.Hook.RaiseKeyUp(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());

        // Interleaved pairs: A down, B down, B up (A still held) -> undo must be refused.
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyDown(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseKeyUp(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.False(h.Engine.RemoveLastRecordedAction());

        // Releasing A completes both pairs; last event is A up -> undo removes A's pair (first event + last event),
        // leaving B re-normalized to 0..50.
        h.Time.AdvanceToMs(250);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.True(h.Engine.RemoveLastRecordedAction());
        var afterA = LastProgress(h);
        Assert.Equal(2, afterA.RawEventCount);
        var bAction = Assert.Single(afterA.Actions);
        Assert.Equal(MacroActionType.KeyPress, bAction.Type);
        Assert.Equal(VkB, bAction.Code);
        Assert.Equal(0, bAction.DelayBeforeMs, 3);
        Assert.Equal(50, bAction.HoldMs, 3);

        // Pending mouse button also blocks undo; after release the last pair can be removed.
        h.Time.AdvanceToMs(300);
        h.Hook.RaiseMouseDown(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.False(h.Engine.RemoveLastRecordedAction());
        h.Time.AdvanceToMs(320);
        h.Hook.RaiseMouseUp(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.True(h.Engine.RemoveLastRecordedAction());
        var afterMouse = LastProgress(h);
        Assert.Equal(2, afterMouse.RawEventCount); // B pair remains
        Assert.Equal(MacroActionType.KeyPress, Assert.Single(afterMouse.Actions).Type);
        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(0, LastProgress(h).RawEventCount);
        Assert.False(h.Engine.RemoveLastRecordedAction());

        // Unmatched captured key-up (key was already down before recording started) makes the stream inconsistent.
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Single(h.Recordings);

        h.Hook.RaiseKeyDown(VkB, ScanB); // pressed while idle -> not captured
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.True(h.Engine.StartRecording());
        h.Hook.RaiseKeyDown(VkA, ScanA);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        h.Hook.RaiseKeyUp(VkB, ScanB); // unmatched captured up
        Assert.True(h.Engine.WaitForInputDrain());
        int countBefore = h.ProgressCount;
        Assert.False(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(countBefore, h.ProgressCount);
        h.Engine.StopRecording();
        var completed = h.Recordings[^1];
        Assert.Single(completed.Actions);
        Assert.Equal(VkA, completed.Actions[0].Code);
    }

    [Fact]
    public void Undo_RemovingInterleavedPairAtStart_RenormalizesRemainingAndFutureTiming()
    {
        using var h = CreateHarness();
        Assert.True(h.Engine.StartRecording());

        // A down at 0 (first event), B down 50, B up 100, A up 150 (last event).
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(50);
        h.Hook.RaiseKeyDown(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyUp(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());

        // The worker is parked at its next periodic boundary (200 ms); undo now is deterministic.
        int before = h.ProgressCount;
        Assert.True(h.Engine.RemoveLastRecordedAction());
        Assert.Equal(before + 1, h.ProgressCount);
        var p = LastProgress(h);
        Assert.Equal(150, p.ElapsedMs, 3); // raw REC timer is unaffected by re-normalization
        Assert.Equal(2, p.RawEventCount);
        var b = Assert.Single(p.Actions);
        Assert.Equal(MacroActionType.KeyPress, b.Type);
        Assert.Equal(VkB, b.Code);
        Assert.Equal(ScanB, b.ScanCode);
        Assert.Equal(0, b.DelayBeforeMs, 3);
        Assert.Equal(50, b.HoldMs, 3);

        // Future events use the shifted raw baseline (new baseline = old first raw + 50 ms):
        // C down at fake 200 -> normalized 150; C up at fake 250 -> normalized 200.
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseKeyDown(VkC, ScanC);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(250);
        h.Hook.RaiseKeyUp(VkC, ScanC);
        Assert.True(h.Engine.WaitForInputDrain());

        // At fake 400 a worker snapshot shows B 0..50 and C 150..200 (delay 100, hold 50).
        h.Time.AdvanceToMs(400);
        TestWait.Until(() =>
            Math.Abs(LastProgress(h).ElapsedMs - 400) < 0.01 &&
            LastProgress(h).RawEventCount == 4 &&
            LastProgress(h).Actions.Count == 2);
        var at400 = LastProgress(h);
        Assert.Equal(4, at400.RawEventCount);
        Assert.Equal(2, at400.Actions.Count);
        Assert.Equal(MacroActionType.KeyPress, at400.Actions[0].Type);
        Assert.Equal(VkB, at400.Actions[0].Code);
        Assert.Equal(0, at400.Actions[0].DelayBeforeMs, 3);
        Assert.Equal(50, at400.Actions[0].HoldMs, 3);
        Assert.Equal(MacroActionType.KeyPress, at400.Actions[1].Type);
        Assert.Equal(VkC, at400.Actions[1].Code);
        Assert.Equal(100, at400.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(50, at400.Actions[1].HoldMs, 3);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(400, completed.DurationMs, 3);
        Assert.Equal(2, completed.Actions.Count);
        Assert.Equal(VkB, completed.Actions[0].Code);
        Assert.Equal(0, completed.Actions[0].DelayBeforeMs, 3);
        Assert.Equal(50, completed.Actions[0].HoldMs, 3);
        Assert.Equal(VkC, completed.Actions[1].Code);
        Assert.Equal(100, completed.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(50, completed.Actions[1].HoldMs, 3);
    }

    [Fact]
    public void Undo_ToEmpty_NextInputRestartsAtZero_AndGetsImmediateFirstProgressAgain()
    {
        using var h = CreateHarness();
        Assert.True(h.Engine.StartRecording());

        // Leading idle 100 ms, then A 100..150 (first input normalized 0).
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == 1);
        Assert.Equal(100, LastProgress(h).ElapsedMs, 3);
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(160);
        Thread.Sleep(5);

        int before = h.ProgressCount;
        Assert.True(h.Engine.RemoveLastRecordedAction()); // removes A pair -> empty draft
        Assert.Equal(before + 1, h.ProgressCount);
        var empty = LastProgress(h);
        Assert.Empty(empty.Actions);
        Assert.Equal(0, empty.RawEventCount);
        Assert.Equal(160, empty.ElapsedMs, 3);
        Assert.Empty(h.Recordings);

        // While empty, passing the old throttle boundary emits nothing.
        h.Time.AdvanceToMs(260);
        Thread.Sleep(15);
        Assert.Equal(before + 1, h.ProgressCount);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // Next input becomes the first input again: immediate snapshot, normalized delay 0, raw timer continues.
        h.Time.AdvanceToMs(300);
        h.Hook.RaiseKeyDown(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == before + 2);
        var firstB = LastProgress(h);
        Assert.Equal(300, firstB.ElapsedMs, 3);
        Assert.Equal(1, firstB.RawEventCount);
        var b = Assert.Single(firstB.Actions);
        Assert.Equal(MacroActionType.KeyPress, b.Type);
        Assert.Equal(VkB, b.Code);
        Assert.Equal(0, b.DelayBeforeMs, 3);
        Assert.Equal(1, b.HoldMs, 3);

        h.Time.AdvanceToMs(350);
        h.Hook.RaiseKeyUp(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(360);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(360, completed.DurationMs, 3);
        var final = Assert.Single(completed.Actions);
        Assert.Equal(VkB, final.Code);
        Assert.Equal(0, final.DelayBeforeMs, 3);
        Assert.Equal(50, final.HoldMs, 3); // 350 - 300
    }

    [Fact]
    public void Undo_FreesAutoStopEventCapacity()
    {
        using var h = CreateHarness();
        Assert.True(h.Engine.StartRecording());

        for (int i = 0; i < RecordingLimits.MaxEvents - 1; i++)
        {
            h.Hook.RaiseWheel(120);
        }

        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // Undo one captured wheel: current event count drops to 9998, freeing capacity.
        Assert.True(h.Engine.RemoveLastRecordedAction());
        var snapshot = LastProgress(h);
        Assert.Equal(RecordingLimits.MaxEvents - 2, snapshot.RawEventCount);
        Assert.Equal(RecordingLimits.MaxEvents - 2, snapshot.Actions.Count);
        Assert.Empty(h.Recordings);

        h.Hook.RaiseWheel(120); // 9999
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Empty(h.Recordings);

        h.Hook.RaiseWheel(120); // 10000 -> Limit auto-stop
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
    }

    [Fact]
    public void Undo_FromProgressHandler_DoesNotDeadlock_AndEmitsNestedEmptySnapshot()
    {
        using var h = CreateHarness();
        bool? undoResult = null;
        int undoAttempts = 0;

        h.Engine.RecordingProgress += (_, args) =>
        {
            if (undoResult == null && args.RawEventCount == 2)
            {
                undoAttempts++;
                undoResult = h.Engine.RemoveLastRecordedAction();
            }
        };

        Assert.True(h.Engine.StartRecording());
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(50);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());

        // The 100 ms periodic snapshot contains the completed A pair and triggers undo from the handler (worker thread).
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => undoResult != null);
        Assert.True(undoResult);
        Assert.Equal(1, undoAttempts);
        TestWait.Until(() => LastProgress(h).RawEventCount == 0 && LastProgress(h).Actions.Count == 0);
        Assert.Equal(100, LastProgress(h).ElapsedMs, 3);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Empty(h.Recordings);

        // Worker continues cleanly; stopping finalizes the remaining (empty) draft.
        h.Time.AdvanceToMs(250);
        Thread.Sleep(15);
        Assert.Equal(0, LastProgress(h).RawEventCount);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Empty(completed.Actions);
        Assert.Equal(1, undoAttempts);
    }

    [Fact]
    public void Undo_ThenStop_FinalActionsContainRemainingActionsOnly()
    {
        using var h = CreateHarness();
        Assert.True(h.Engine.StartRecording());

        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(50);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(100);
        h.Hook.RaiseKeyDown(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyUp(VkB, ScanB);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());

        Assert.True(h.Engine.RemoveLastRecordedAction()); // drop the wheel
        var snapshot = LastProgress(h);
        Assert.Equal(4, snapshot.RawEventCount);
        Assert.Equal(2, snapshot.Actions.Count);
        Assert.Equal(200, snapshot.ElapsedMs, 3);
        Assert.Empty(h.Recordings);

        h.Time.AdvanceToMs(250);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        int progressAtStop = h.ProgressCount;

        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(250, completed.DurationMs, 3);
        Assert.Equal(2, completed.Actions.Count);
        Assert.Equal(MacroActionType.KeyPress, completed.Actions[0].Type);
        Assert.Equal(VkA, completed.Actions[0].Code);
        Assert.Equal(0, completed.Actions[0].DelayBeforeMs, 3);
        Assert.Equal(50, completed.Actions[0].HoldMs, 3);
        Assert.Equal(MacroActionType.KeyPress, completed.Actions[1].Type);
        Assert.Equal(VkB, completed.Actions[1].Code);
        Assert.Equal(50, completed.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(50, completed.Actions[1].HoldMs, 3);

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(15);
        Assert.Equal(progressAtStop, h.ProgressCount);
        Assert.Single(h.Recordings);
    }
}
