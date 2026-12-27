using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>Optional recording pre-roll (SetRecordingPreRoll): 0 = immediate, 1..5 s = CountdownRecording.</summary>
public class RecordingPreRollTests
{
    private const int VkA = 0x41;
    private const int ScanA = 0x1E;
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;
    private const int VkF10 = 0x79;
    private const int ScanF10 = 0x44;

    private static EngineHarness CreateWithMacros()
    {
        var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "m1",
            "Triggered",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x58, 0x2D, 0, 10) },
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        var hold = TestConfigs.HoldMacro(
            "hold",
            "Repeater",
            InputTargetKind.Key,
            0x46,
            0x21,
            intervalMs: 100,
            holdMs: 40,
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF10));
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped),
            new[] { macro, hold },
            TestConfigs.ControlHotkeys());
        return h;
    }

    [Fact]
    public void PreRoll_CountsDownWithIncreasingElapsed_TransitionsAtDeadline_ThenRecordingClockStarts()
    {
        using var h = CreateWithMacros();
        h.Engine.SetRecordingPreRoll(3);

        Assert.True(h.Engine.StartRecording());
        var initial = h.Engine.Status;
        Assert.Equal(EngineActivity.CountdownRecording, initial.Activity);
        Assert.Equal(3000, initial.TargetDurationMs);
        Assert.Equal(0, initial.ElapsedMs, 3);
        Assert.Null(initial.Detail);
        Assert.Null(initial.Message);
        Assert.Equal(0, initial.ClickCount);
        Assert.Null(initial.TargetClicks);
        Assert.False(initial.IsPaused);
        Assert.Equal(0, h.ProgressCount);
        Assert.Empty(h.Recordings);

        // Countdown elapsed updates at ~10 Hz; drive each boundary.
        for (int t = 100; t <= 2900; t += 100)
        {
            h.Time.AdvanceToMs(t);
            int wanted = t;
            TestWait.Until(
                () => h.Engine.Status.Activity == EngineActivity.CountdownRecording && Math.Abs(h.Engine.Status.ElapsedMs - wanted) < 0.01,
                because: $"countdown elapsed should reach {t} ms");
        }

        var countdownStatuses = h.StatusSnapshot().Where(s => s.Activity == EngineActivity.CountdownRecording).ToList();
        Assert.True(countdownStatuses.Count >= 29, $"Expected ~10 Hz countdown updates, got {countdownStatuses.Count}.");
        Assert.All(countdownStatuses, s =>
        {
            Assert.Equal(3000, s.TargetDurationMs);
            Assert.Null(s.Detail);
            Assert.Equal(0, s.ClickCount);
            Assert.False(s.IsPaused);
        });
        for (int i = 1; i < countdownStatuses.Count; i++)
        {
            Assert.True(countdownStatuses[i].ElapsedMs > countdownStatuses[i - 1].ElapsedMs, "Countdown ElapsedMs must increase.");
        }

        Assert.Equal(0, h.ProgressCount);
        Assert.Empty(h.Recordings);

        // Still counting down just before the exact pre-roll boundary (last published elapsed is 2900).
        h.Time.AdvanceToMs(2999);
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Equal(2900, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(0, h.ProgressCount);

        // Transitions to Recording exactly at the 3000 ms deadline; no progress/completion yet.
        h.Time.AdvanceToMs(3000);
        TestWait.Status(h, EngineActivity.Recording);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Equal(0, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(0, h.ProgressCount);
        Assert.Empty(h.Recordings);

        var statuses = h.StatusSnapshot();
        Assert.Equal(EngineActivity.Recording, statuses[^1].Activity);
        Assert.Equal(EngineActivity.CountdownRecording, statuses[^2].Activity);

        // Recording clock starts at Recording start (fake 3000), not at countdown start.
        h.Time.AdvanceToMs(3500); // 500 ms leading idle after Recording began
        Thread.Sleep(10);
        Assert.Equal(0, h.ProgressCount);

        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == 1);
        var first = h.ProgressSnapshot()[0];
        Assert.Equal(500, first.ElapsedMs, 3); // raw time since Recording started (3500 - 3000)
        Assert.Equal(1, first.RawEventCount);
        var act = Assert.Single(first.Actions);
        Assert.Equal(MacroActionType.KeyPress, act.Type);
        Assert.Equal(VkA, act.Code);
        Assert.Equal(ScanA, act.ScanCode);
        Assert.Equal(0, act.DelayBeforeMs, 3);
        Assert.Equal(1, act.HoldMs, 3);

        // Held key grows; normalized timeline starts at the first input (3500 raw -> normalized 0).
        h.Time.AdvanceToMs(3600);
        TestWait.Until(() => h.ProgressCount >= 2);
        var second = h.ProgressSnapshot()[^1];
        Assert.Equal(600, second.ElapsedMs, 3);
        Assert.Equal(100, Assert.Single(second.Actions).HoldMs, 3);

        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(3700);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(700, completed.DurationMs, 3); // raw time since Recording started (3700 - 3000)
        var final = Assert.Single(completed.Actions);
        Assert.Equal(VkA, final.Code);
        Assert.Equal(0, final.DelayBeforeMs, 3);
        Assert.Equal(100, final.HoldMs, 3);
    }

    [Fact]
    public void PreRoll_F7_CancelsCountdownToIdle_WithoutRecordingCompleted_AndCanStartAgain()
    {
        using var h = CreateWithMacros();
        h.Engine.SetRecordingPreRoll(2);

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Equal(2000, h.Engine.Status.TargetDurationMs);
        Assert.Equal(0, h.ProgressCount);

        h.Time.AdvanceToMs(500);
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);

        // F7 again cancels the countdown: Idle, no RecordingCompleted, no progress.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Recordings);
        Assert.Equal(0, h.ProgressCount);

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(15);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Empty(h.Recordings);
        Assert.Equal(0, h.ProgressCount);

        // Starting again runs the countdown and then records normally.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);

        h.Time.AdvanceToMs(5000 + 2000);
        TestWait.Status(h, EngineActivity.Recording);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF7, HotkeyDefaults.ScanF7);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Empty(completed.Actions);
    }

    [Fact]
    public void PreRoll_StopRecording_StopAll_AndEmergency_CancelCountdown_WithoutRecordingCompleted()
    {
        // UI StopRecording cancels countdown.
        using (var h = CreateWithMacros())
        {
            h.Engine.SetRecordingPreRoll(2);
            Assert.True(h.Engine.StartRecording());
            Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
            h.Time.AdvanceToMs(500);
            h.Engine.StopRecording();
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Empty(h.Recordings);
            Assert.Equal(0, h.ProgressCount);
            h.Time.AdvanceToMs(4000);
            Thread.Sleep(15);
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Empty(h.Recordings);
            Assert.Equal(0, h.ProgressCount);
        }

        // StopAll cancels countdown.
        using (var h = CreateWithMacros())
        {
            h.Engine.SetRecordingPreRoll(2);
            Assert.True(h.Engine.StartRecording());
            h.Time.AdvanceToMs(500);
            h.Engine.StopAll();
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Empty(h.Recordings);
            h.Time.AdvanceToMs(4000);
            Thread.Sleep(15);
            Assert.Empty(h.Recordings);
            Assert.Equal(0, h.ProgressCount);
        }

        // Emergency Stop (Pause) cancels countdown.
        using (var h = CreateWithMacros())
        {
            h.Engine.SetRecordingPreRoll(2);
            Assert.True(h.Engine.StartRecording());
            h.Time.AdvanceToMs(500);
            h.Hook.RaiseKeyTap(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Empty(h.Recordings);
            h.Time.AdvanceToMs(4000);
            Thread.Sleep(15);
            Assert.Empty(h.Recordings);
            Assert.Equal(0, h.ProgressCount);
        }

        // Dispose during countdown cleans up without RecordingCompleted.
        var disposed = CreateWithMacros();
        try
        {
            disposed.Engine.SetRecordingPreRoll(2);
            Assert.True(disposed.Engine.StartRecording());
            disposed.Time.AdvanceToMs(500);
            disposed.Engine.Dispose();
            Assert.Equal(EngineActivity.Idle, disposed.Engine.Status.Activity);
            Assert.Empty(disposed.Recordings);
            Assert.True(disposed.Hook.Disposed);
            Assert.True(disposed.Time.Disposed);
            disposed.Engine.Dispose(); // idempotent
            Assert.Equal(1, disposed.Hook.DisposeCount);
        }
        finally
        {
            disposed.Dispose();
        }
    }

    [Fact]
    public void PreRoll_ZeroAndNegative_AreImmediate_FiveSecondsClamp_AndChangingDuringCountdownDoesNotAffectIt()
    {
        using var h = CreateWithMacros();

        // Default 0: immediate recording, no CountdownRecording status at all.
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.DoesNotContain(h.StatusSnapshot(), s => s.Activity == EngineActivity.CountdownRecording);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Single(h.Recordings);

        // Negative is treated as 0: immediate.
        h.Engine.SetRecordingPreRoll(-4);
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Engine.StopRecording();
        Assert.Equal(2, h.Recordings.Count);

        // Greater than 5 clamps to 5 seconds (5000 ms).
        h.Engine.SetRecordingPreRoll(99);
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Equal(5000, h.Engine.Status.TargetDurationMs);

        // Changing the pre-roll during the active countdown must not alter it.
        h.Time.AdvanceToMs(300);
        h.Engine.SetRecordingPreRoll(1);
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Equal(5000, h.Engine.Status.TargetDurationMs);

        h.Time.AdvanceToMs(4999);
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(5000);
        TestWait.Status(h, EngineActivity.Recording);
        h.Engine.StopRecording();
        Assert.Equal(3, h.Recordings.Count);
        Assert.Equal(RecordingStopReason.User, h.Recordings[2].Reason);

        // The next recording uses the newly configured 1-second pre-roll.
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Equal(1000, h.Engine.Status.TargetDurationMs);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Back to 0: immediate again.
        h.Engine.SetRecordingPreRoll(0);
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void PreRoll_CountdownIgnoresHotkeysCaptureAndPhysicalInput_FromAnyWorkspace()
    {
        using var h = CreateWithMacros();
        h.Engine.SetRecordingPreRoll(2);
        h.UseMacro("m1");

        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.False(h.Engine.StartRecording());

        // All of these must be ignored during the pre-roll countdown and must not be captured.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6); // primary
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5); // capture
        h.Hook.RaiseKeyTap(VkF9, ScanF9); // macro trigger
        h.Hook.RaiseKeyTap(VkF10, ScanF10); // hold-to-repeat trigger
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8); // stop macro
        h.Hook.RaiseKeyDown(VkA, ScanA); // physical input during countdown: not captured
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(200);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        h.Hook.RaiseMouseDown(MouseButtonKind.Left);
        h.Hook.RaiseMouseUp(MouseButtonKind.Left);
        h.Hook.RaiseWheel(120);
        Assert.True(h.Engine.WaitForInputDrain());

        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Empty(h.CapturedPoints);
        Assert.Empty(h.Injector.Events);
        Assert.Equal(0, h.ProgressCount);
        Assert.Empty(h.Recordings);

        // Countdown completes; nothing from the countdown was recorded.
        h.Time.AdvanceToMs(2000);
        TestWait.Status(h, EngineActivity.Recording);
        h.Time.AdvanceToMs(2500);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Empty(completed.Actions);
        Assert.Equal(0, h.ProgressCount);

        // Workspace is irrelevant: pre-roll countdown and recording also start from None.
        h.UseNone();
        h.Engine.SetRecordingPreRoll(1);
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Equal(1000, h.Engine.Status.TargetDurationMs);
        h.Time.AdvanceToMs(3500);
        TestWait.Status(h, EngineActivity.Recording);
        h.Time.AdvanceToMs(3600);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(2, h.Recordings.Count);
    }

    [Fact]
    public void PreRoll_StartRecordingFromError_ClearsError_AndCountsDown()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 0, repeat: RepeatMode.FixedCount, repeatCount: 1), hotkeys: TestConfigs.ControlHotkeys());
        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);

        h.Engine.SetRecordingPreRoll(1);
        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.CountdownRecording, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);
        Assert.Equal(1000, h.Engine.Status.TargetDurationMs);

        h.Time.AdvanceToMs(1000);
        TestWait.Status(h, EngineActivity.Recording);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Null(h.Engine.Status.Message);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Empty(completed.Actions);
    }
}
