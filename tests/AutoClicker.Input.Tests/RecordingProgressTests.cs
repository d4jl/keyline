using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>Immediate recording live progress (RecordingProgress), throttling, ordering and deadlock safety.</summary>
public class RecordingProgressTests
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

    private static RecordingProgressEventArgs LastProgress(EngineHarness h) => h.ProgressSnapshot()[^1];

    [Fact]
    public void Progress_ImmediateOnFirstInput_GrowsHeldKey_AndIsThrottled()
    {
        using var h = CreateWithTriggerMacro();
        const int firstInputRawMs = 300;

        Assert.True(h.Engine.StartRecording());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // Leading idle before any input: no progress is raised.
        h.Time.AdvanceToMs(firstInputRawMs);
        Thread.Sleep(10);
        Assert.Equal(0, h.ProgressCount);

        // First physical input: progress #1 appears immediately with no clock advance.
        h.Hook.RaiseKeyDown(0x46, 0x21); // F
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == 1);
        Assert.Equal(firstInputRawMs, h.Time.NowMs, 3);

        var first = LastProgress(h);
        Assert.Equal(firstInputRawMs, first.ElapsedMs, 3); // REC timer since StartRecording (untrimmed)
        Assert.Equal(1, first.RawEventCount);
        var held = Assert.Single(first.Actions);
        Assert.Equal(MacroActionType.KeyPress, held.Type);
        Assert.Equal(0x46, held.Code);
        Assert.Equal(0x21, held.ScanCode);
        Assert.Equal(0, held.DelayBeforeMs, 3);
        Assert.Equal(1, held.HoldMs, 3);

        // At the throttle boundary the still-held key shows a growing hold (fake 400 -> hold 100).
        h.Time.AdvanceToMs(400);
        TestWait.Until(() => h.ProgressCount >= 2);
        var second = LastProgress(h);
        Assert.Equal(400, second.ElapsedMs, 3);
        Assert.Equal(1, second.RawEventCount);
        held = Assert.Single(second.Actions);
        Assert.Equal(0, held.DelayBeforeMs, 3);
        Assert.Equal(100, held.HoldMs, 3);

        // Only 50 ms later: new input does not bypass the throttle.
        h.Time.AdvanceToMs(450);
        h.Hook.RaiseKeyUp(0x46, 0x21);
        Assert.True(h.Engine.WaitForInputDrain());
        Thread.Sleep(10);
        Assert.Equal(2, h.ProgressCount);

        // Next throttle boundary at 500 includes the release: hold closed at normalized 150 (raw 450 - 300).
        h.Time.AdvanceToMs(500);
        TestWait.Until(() => h.ProgressCount == 3);
        var third = LastProgress(h);
        Assert.Equal(500, third.ElapsedMs, 3);
        Assert.Equal(2, third.RawEventCount);
        held = Assert.Single(third.Actions);
        Assert.Equal(0, held.DelayBeforeMs, 3);
        Assert.Equal(150, held.HoldMs, 3);

        // 50 ms later (550): still throttled, no new snapshot.
        h.Time.AdvanceToMs(550);
        Thread.Sleep(10);
        Assert.Equal(3, h.ProgressCount);

        // Every 100 ms boundary from 600 through 1300 raises exactly one snapshot (~10 Hz, never faster).
        int expected = 3;
        for (int t = 600; t <= 1300; t += 100)
        {
            h.Time.AdvanceToMs(t);
            expected++;
            int wanted = expected;
            TestWait.Until(() => h.ProgressCount >= wanted);
            Thread.Sleep(2);
            Assert.Equal(wanted, h.ProgressCount);
        }

        TestWait.Until(() => h.ProgressCount == 11);
        Thread.Sleep(10);
        var all = h.ProgressSnapshot();
        Assert.Equal(11, all.Count); // first immediate at 300 + 10 snapshots at 400..1300

        // First event at 300, then the next one no earlier than 400; subsequent deltas >= ~100 ms.
        Assert.Equal(firstInputRawMs, all[0].ElapsedMs, 3);
        for (int i = 1; i < all.Count; i++)
        {
            double delta = all[i].ElapsedMs - all[i - 1].ElapsedMs;
            Assert.True(delta >= 99.9, $"Progress events {i - 1}->{i} were only {delta:F2} ms apart.");
            Assert.True(all[i].ElapsedMs >= all[i - 1].ElapsedMs);
        }

        // Stop: finalize synchronously; no progress after completion.
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        int progressAtStop = h.ProgressCount;
        Assert.Equal("status:Idle", h.EventOrder[^2]);
        Assert.Equal("recordingCompleted:User", h.EventOrder[^1]);
        Assert.DoesNotContain("progress", h.EventOrder.Skip(h.EventOrder.Count - 2));

        h.Time.AdvanceToMs(3000);
        Thread.Sleep(20);
        Assert.Equal(progressAtStop, h.ProgressCount);
        var completed = h.SingleRecording();
        Assert.Single(completed.Actions);
        Assert.Equal(150, completed.Actions[0].HoldMs, 3);
    }

    [Fact]
    public void Progress_TracksMouseHoldsAndWheel_AndExcludesControlsTriggersAndInjectedInputs()
    {
        using var h = CreateWithTriggerMacro();

        Assert.True(h.Engine.StartRecording());
        h.Time.AdvanceToMs(100); // leading idle, trimmed from the timeline
        Assert.Equal(0, h.ProgressCount);

        // A down at raw 100 (normalized 0).
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount == 1);
        var p1 = LastProgress(h);
        Assert.Equal(100, p1.ElapsedMs, 3);
        Assert.Equal(1, p1.RawEventCount);
        Assert.Single(p1.Actions);

        // A up at raw 150 (normalized 50, hold 50).
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyUp(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());

        // Raw 200: throttle snapshot has A closed at hold 50, delay 0.
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.ProgressCount >= 2);
        var p2 = LastProgress(h);
        Assert.Equal(200, p2.ElapsedMs, 3);
        Assert.Equal(2, p2.RawEventCount);
        var aPress = Assert.Single(p2.Actions);
        Assert.Equal(MacroActionType.KeyPress, aPress.Type);
        Assert.Equal(VkA, aPress.Code);
        Assert.Equal(0, aPress.DelayBeforeMs, 3);
        Assert.Equal(50, aPress.HoldMs, 3);

        // Left mouse down at raw 200 (normalized 100), up at raw 260 (normalized 160, hold 60).
        h.Hook.RaiseMouseDown(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(260);
        h.Hook.RaiseMouseUp(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());

        // Raw 300 (normalized 200): A (delay 0, hold 50), Left mouse (delay 50, hold 60).
        h.Time.AdvanceToMs(300);
        TestWait.Until(() => h.ProgressCount >= 3);
        var p3 = LastProgress(h);
        Assert.Equal(300, p3.ElapsedMs, 3);
        Assert.Equal(4, p3.RawEventCount);
        Assert.Equal(2, p3.Actions.Count);
        Assert.Equal(VkA, p3.Actions[0].Code);
        Assert.Equal(0, p3.Actions[0].DelayBeforeMs, 3);
        Assert.Equal(50, p3.Actions[0].HoldMs, 3);
        Assert.Equal(MacroActionType.MouseButtonPress, p3.Actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, p3.Actions[1].Code);
        Assert.Equal(50, p3.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(60, p3.Actions[1].HoldMs, 3);

        // Wheel at raw 300 (normalized 200, delay 40); excluded controls/triggers/injected inputs are ignored.
        h.Hook.RaiseWheel(120);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        h.Hook.RaiseInjectedKeyTap(0x42, 0x30);
        h.Hook.RaiseInjectedMouseTap(MouseButtonKind.Right);
        h.Hook.RaiseWheel(-120, injected: true);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);

        // Raw 400: completed snapshot has A, Left mouse, Wheel; raw count still 5 (only physical included events).
        h.Time.AdvanceToMs(400);
        TestWait.Until(() => h.ProgressCount >= 4);
        var p4 = LastProgress(h);
        Assert.Equal(400, p4.ElapsedMs, 3);
        Assert.Equal(5, p4.RawEventCount);
        Assert.Equal(3, p4.Actions.Count);
        Assert.Equal(MacroActionType.KeyPress, p4.Actions[0].Type);
        Assert.Equal(VkA, p4.Actions[0].Code);
        Assert.Equal(0, p4.Actions[0].DelayBeforeMs, 3);
        Assert.Equal(50, p4.Actions[0].HoldMs, 3);
        Assert.Equal(MacroActionType.MouseButtonPress, p4.Actions[1].Type);
        Assert.Equal((int)MouseButtonKind.Left, p4.Actions[1].Code);
        Assert.Equal(50, p4.Actions[1].DelayBeforeMs, 3);
        Assert.Equal(60, p4.Actions[1].HoldMs, 3);
        Assert.Equal(MacroActionType.MouseWheel, p4.Actions[2].Type);
        Assert.Equal(120, p4.Actions[2].WheelDelta);
        Assert.Equal(40, p4.Actions[2].DelayBeforeMs, 3);

        // No progress snapshot contains excluded or injected inputs.
        var excluded = new HashSet<int>
        {
            HotkeyDefaults.VkF5,
            HotkeyDefaults.VkF6,
            HotkeyDefaults.VkF8,
            VkF9,
            0x42,
            (int)MouseButtonKind.Right,
        };
        foreach (var progress in h.ProgressSnapshot())
        {
            Assert.True(progress.RawEventCount <= 5);
            Assert.DoesNotContain(progress.Actions, a => a.Type == MacroActionType.KeyPress && excluded.Contains(a.Code));
            Assert.DoesNotContain(progress.Actions, a => a.Type == MacroActionType.MouseButtonPress && excluded.Contains(a.Code));
            Assert.DoesNotContain(progress.Actions, a => a.Type == MacroActionType.MouseWheel && a.WheelDelta != 120);
        }

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        var completed = h.SingleRecording();
        Assert.Equal(3, completed.Actions.Count);
        Assert.Equal(400, completed.DurationMs, 3);
        Assert.Equal(MacroActionType.MouseWheel, completed.Actions[2].Type);
        Assert.Equal(120, completed.Actions[2].WheelDelta);
    }

    [Fact]
    public void Progress_NoEventsBeforeFirstInput_ExcludedAndInjectedDoNotStartTimeline()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());

        // Excluded hotkeys, macro triggers and injected inputs never set the first input timestamp.
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF6, HotkeyDefaults.ScanF6);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF5, HotkeyDefaults.ScanF5);
        h.Hook.RaiseKeyTap(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
        h.Hook.RaiseKeyTap(VkF9, ScanF9);
        h.Hook.RaiseInjectedKeyTap(VkA, ScanA);
        h.Hook.RaiseInjectedMouseTap(MouseButtonKind.Left);
        h.Hook.RaiseWheel(120, injected: true);
        Assert.True(h.Engine.WaitForInputDrain());

        for (int t = 100; t <= 1000; t += 100)
        {
            h.Time.AdvanceToMs(t);
        }

        Thread.Sleep(20);
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.Equal(0, h.ProgressCount);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(0, h.ProgressCount);
        var completed = h.SingleRecording();
        Assert.Empty(completed.Actions);
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Equal(
            new[] { "status:Recording", "status:Idle", "recordingCompleted:User" },
            h.EventOrder.ToArray());
    }

    [Fact]
    public void Progress_EventBurst_IsCoalesced_NoFlood()
    {
        using var h = CreateWithTriggerMacro();
        Assert.True(h.Engine.StartRecording());

        // 50 wheel events at the same timestamp: only one immediate snapshot is emitted at that time.
        for (int i = 0; i < 50; i++)
        {
            h.Hook.RaiseWheel(120);
        }

        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount >= 1);
        Thread.Sleep(20);
        Assert.Equal(1, h.ProgressCount);
        var first = LastProgress(h);
        Assert.InRange(first.RawEventCount, 1, 50);
        Assert.Equal(0, first.ElapsedMs, 3);

        // A single 500 ms clock jump emits one coalesced snapshot at the wake, not a burst of 5.
        h.Time.AdvanceToMs(500);
        TestWait.Until(() => h.ProgressCount >= 2);
        Thread.Sleep(20);
        Assert.Equal(2, h.ProgressCount);
        var second = LastProgress(h);
        Assert.Equal(50, second.RawEventCount);
        Assert.Equal(500, second.ElapsedMs, 3);
        Assert.Equal(50, second.Actions.Count);
        Assert.All(second.Actions, a =>
        {
            Assert.Equal(MacroActionType.MouseWheel, a.Type);
            Assert.Equal(120, a.WheelDelta);
        });

        h.Time.AdvanceToMs(600);
        TestWait.Until(() => h.ProgressCount == 3);
        Assert.Equal(600, LastProgress(h).ElapsedMs, 3);
        Assert.Equal(50, LastProgress(h).RawEventCount);

        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Single(h.Recordings);
        Assert.Equal(50, h.SingleRecording().Actions.Count);
    }

    [Fact]
    public void Progress_HandlerCallingStopRecording_DoesNotDeadlock_AndStopsCleanly()
    {
        using var h = CreateWithTriggerMacro();
        int handled = 0;
        bool stopCalled = false;
        h.Engine.RecordingProgress += (_, _) =>
        {
            Interlocked.Increment(ref handled);
            if (!stopCalled)
            {
                stopCalled = true;
                h.Engine.StopRecording();
            }
        };

        Assert.True(h.Engine.StartRecording());
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());

        TestWait.Status(h, EngineActivity.Idle);
        TestWait.Until(() => h.Recordings.Count == 1);
        Assert.Equal(1, Volatile.Read(ref handled));
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.User, completed.Reason);
        Assert.Single(completed.Actions);
        Assert.Equal(VkA, completed.Actions[0].Code);
        Assert.Equal("status:Idle", h.EventOrder[^2]);
        Assert.Equal("recordingCompleted:User", h.EventOrder[^1]);

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(15);
        Assert.Single(h.Recordings);
        Assert.Equal(1, Volatile.Read(ref handled));
    }

    [Fact]
    public void Progress_HandlerCallingStopAll_DoesNotDeadlock_AndReportsEmergency()
    {
        using var h = CreateWithTriggerMacro();
        int handled = 0;
        bool stopCalled = false;
        h.Engine.RecordingProgress += (_, _) =>
        {
            Interlocked.Increment(ref handled);
            if (!stopCalled)
            {
                stopCalled = true;
                h.Engine.StopAll();
            }
        };

        Assert.True(h.Engine.StartRecording());
        h.Hook.RaiseMouseDown(MouseButtonKind.Left);
        Assert.True(h.Engine.WaitForInputDrain());

        TestWait.Status(h, EngineActivity.Idle);
        TestWait.Until(() => h.Recordings.Count == 1);
        Assert.Equal(1, Volatile.Read(ref handled));
        var completed = h.SingleRecording();
        Assert.Equal(RecordingStopReason.Emergency, completed.Reason);
        var action = Assert.Single(completed.Actions);
        Assert.Equal(MacroActionType.MouseButtonPress, action.Type);
        Assert.Equal((int)MouseButtonKind.Left, action.Code);
        Assert.Equal("status:Idle", h.EventOrder[^2]);
        Assert.Equal("recordingCompleted:Emergency", h.EventOrder[^1]);

        h.Hook.RaiseMouseUp(MouseButtonKind.Left);
        h.Time.AdvanceToMs(1000);
        Thread.Sleep(15);
        Assert.Single(h.Recordings);
        Assert.Equal(1, Volatile.Read(ref handled));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public async Task Progress_HandlerCallingStopRecordingOnUiThreadStyle_DoesNotDeadlock()
    {
        // UI-thread style stop while the worker is actively emitting progress snapshots.
        using var h = CreateWithTriggerMacro();
        var release = new ManualResetEventSlim(false);
        h.Engine.RecordingProgress += (_, _) =>
        {
            // Slow handler increases the chance of a concurrent StopRecording while the worker holds the event gate.
            release.Wait(100);
        };

        Assert.True(h.Engine.StartRecording());
        h.Hook.RaiseKeyDown(VkA, ScanA);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.ProgressCount >= 1);

        h.Time.AdvanceToMs(100);
        var stopTask = Task.Run(() => h.Engine.StopRecording());
        release.Set();
        var finished = await Task.WhenAny(stopTask, Task.Delay(3000));
        Assert.Same(stopTask, finished);
        await stopTask;
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Single(h.Recordings);
    }
}
