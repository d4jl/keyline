using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class ClickerTests
{
    [Fact]
    public void FixedCount_Single_SendsExactlyNLeftClicks_AndCompletesWithFinalCounts()
    {
        using var h = new EngineHarness();
        h.Injector.Cursor = new CursorPoint(10, 20);
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 5));

        Assert.True(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(5, h.Engine.Status.TargetClicks);
        Assert.Null(h.Engine.Status.TargetDurationMs);
        Assert.Equal(0, h.Engine.Status.ClickCount);

        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // At 100 ms the second click lands and a throttled live status is published.
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Until(() => h.Engine.Status.ClickCount == 2, because: "live status should report ClickCount 2");
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(100, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(5, h.Engine.Status.TargetClicks);

        for (int i = 3; i <= 5; i++)
        {
            h.Time.AdvanceToMs((i - 1) * 100);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == i);
        }

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(5, h.Engine.Status.ClickCount);
        Assert.Null(h.Engine.Status.Message);
        Assert.Equal(400, h.Engine.Status.ElapsedMs, 3);
        Assert.Null(h.Engine.Status.TargetClicks);

        var events = h.Injector.Events;
        var downs = events.Where(e => e.Kind == FakeInputKind.MouseDown).ToList();
        var ups = events.Where(e => e.Kind == FakeInputKind.MouseUp).ToList();
        Assert.Equal(5, downs.Count);
        Assert.Equal(5, ups.Count);
        Assert.All(downs, d => Assert.Equal((int)MouseButtonKind.Left, d.Code));
        Assert.All(ups, u => Assert.Equal((int)MouseButtonKind.Left, u.Code));

        // Every press is followed immediately by its release (nothing left held).
        for (int i = 0; i < downs.Count; i++)
        {
            int downIndex = events.ToList().IndexOf(downs[i]);
            Assert.Equal(FakeInputKind.MouseUp, events[downIndex + 1].Kind);
        }

        // Status stream: starts Running, live updates throttled, ends Idle with final counts.
        var statuses = h.StatusSnapshot();
        Assert.Equal(EngineActivity.RunningClicker, statuses[0].Activity);
        Assert.Equal(EngineActivity.Idle, statuses[^1].Activity);
        Assert.Equal(5, statuses[^1].ClickCount);
        var runningStatuses = statuses.Where(s => s.Activity == EngineActivity.RunningClicker).ToList();
        Assert.True(runningStatuses.Count <= 6, $"Expected at most 6 running statuses over 400 ms, got {runningStatuses.Count}.");
        for (int i = 2; i < runningStatuses.Count; i++)
        {
            Assert.True(
                runningStatuses[i].ElapsedMs - runningStatuses[i - 1].ElapsedMs >= 99.9,
                "Live status updates must be throttled to at most 10 per second.");
        }

        // Nothing more happens after completion.
        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void TripleClick_FixedCount_Five_SendsThreeThenTwoPairs_SpacedByGap_OnConfiguredButton()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 500,
            clickType: ClickType.Triple,
            repeat: RepeatMode.FixedCount,
            repeatCount: 5,
            button: MouseButtonKind.Right,
            multiClickGapMs: 50));

        Assert.True(h.Engine.StartClicker());

        // Tick 0 at t=0: first pair immediately, second after the 50 ms gap, third after another 50 ms.
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked(); // parked in the inter-click gap wait
        h.Time.AdvanceToMs(40);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(49);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));

        // Next tick at 500 ms: only two clicks remain, so only two pairs are sent.
        h.Time.AdvanceToMs(499);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(500);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 4);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(550);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 5);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(5, h.Engine.Status.ClickCount);
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.All(h.Injector.Events.Where(e => e.Kind == FakeInputKind.MouseDown), e => Assert.Equal((int)MouseButtonKind.Right, e.Code));
        Assert.All(h.Injector.Events.Where(e => e.Kind == FakeInputKind.MouseUp), e => Assert.Equal((int)MouseButtonKind.Right, e.Code));

        // Stop at 550 ms; no tick at 1000 ms.
        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseDown));
    }

    [Fact]
    public void DoubleClick_FixedCount_Three_SendsTwoThenOnePair()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 200,
            clickType: ClickType.Double,
            repeat: RepeatMode.FixedCount,
            repeatCount: 3,
            multiClickGapMs: 50));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked(); // parked in the 50 ms inter-click gap
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        h.Time.AdvanceToMs(199);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, h.Engine.Status.ClickCount);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void ToggleClicker_StopsDuringMultiClickGap_LeavingOnlyCompletedPairs()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 1000,
            clickType: ClickType.Triple,
            repeat: RepeatMode.UntilStopped,
            multiClickGapMs: 50));

        Assert.True(h.Engine.ToggleClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);

        // Worker is now waiting for the 50 ms gap before the second pair.
        Assert.False(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal(1, h.Engine.Status.ClickCount);

        h.Time.AdvanceToMs(5000);
        Thread.Sleep(10);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public async Task StopDuringInjection_StillReleasesTheButton_WithinTheSamePair()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 1000, clickType: ClickType.Triple, repeat: RepeatMode.UntilStopped));

        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        h.Injector.AfterInject = e =>
        {
            if (e.Kind == FakeInputKind.MouseDown)
            {
                entered.Set();
                release.Wait(10_000);
            }
        };

        Assert.True(h.Engine.StartClicker());
        Assert.True(entered.Wait(10_000));

        var stopTask = Task.Run(() => h.Engine.StopClicker());
        await Task.Delay(20);
        Assert.False(stopTask.IsCompleted);

        release.Set();
        var completed = await Task.WhenAny(stopTask, Task.Delay(10_000));
        Assert.Same(stopTask, completed);
        await stopTask;
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        var presses = h.Injector.Events.Where(e => e.Kind is FakeInputKind.MouseDown or FakeInputKind.MouseUp).ToList();
        Assert.Equal(2, presses.Count);
        Assert.Equal(FakeInputKind.MouseDown, presses[0].Kind);
        Assert.Equal(FakeInputKind.MouseUp, presses[1].Kind);
    }

    [Fact]
    public void FollowCursor_ReadsCursorAtEveryClick_AndMovesThere()
    {
        using var h = new EngineHarness();
        h.Injector.Cursor = new CursorPoint(10, 20);
        h.Injector.Clear();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2, position: PositionMode.FollowCursor));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        h.Injector.Cursor = new CursorPoint(300, 400);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Status(h, EngineActivity.Idle);

        var moves = h.Injector.Events.Where(e => e.Kind == FakeInputKind.MouseMove).ToList();
        Assert.Equal(2, moves.Count);
        Assert.Equal((10, 20), (moves[0].X, moves[0].Y));
        Assert.Equal((300, 400), (moves[1].X, moves[1].Y));
        Assert.Equal(2, h.Injector.CursorReads);
    }

    [Fact]
    public void FixedPoint_AlwaysInjectsAtConfiguredPoint_AndDoesNotReadCursor()
    {
        using var h = new EngineHarness();
        h.Injector.Cursor = new CursorPoint(999, 999);
        var config = TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2, position: PositionMode.FixedPoint);
        config.FixedX = -500;
        config.FixedY = 250;
        h.Configure(config);

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Status(h, EngineActivity.Idle);

        var moves = h.Injector.Events.Where(e => e.Kind == FakeInputKind.MouseMove).ToList();
        Assert.Equal(2, moves.Count);
        Assert.All(moves, m => Assert.Equal((-500, 250), (m.X, m.Y)));
        Assert.Equal(0, h.Injector.CursorReads);
        Assert.Equal(2, h.Engine.Status.ClickCount);
    }

    [Fact]
    public void FixedDuration_StopsOnceTickStartReachesDuration_AndRunsOutTheDuration()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 100,
            repeat: RepeatMode.FixedDuration,
            durationSeconds: 0.5));

        Assert.True(h.Engine.StartClicker());
        Assert.Equal(500, h.Engine.Status.TargetDurationMs);
        Assert.Null(h.Engine.Status.TargetClicks);

        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        for (int i = 2; i <= 5; i++)
        {
            h.Time.AdvanceToMs((i - 1) * 100);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == i);
        }

        // At 450 ms the 500 ms boundary has not been reached yet.
        h.Time.AdvanceToMs(450);
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(500);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(5, h.Engine.Status.ClickCount);
        Assert.Equal(500, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(5, h.Injector.Count(FakeInputKind.MouseDown));
    }

    [Fact]
    public void StartDelay_CountsDownThenRuns()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 1, delaySeconds: 2));

        Assert.True(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.CountdownClicker, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Detail));
        Assert.Equal(1, h.Engine.Status.TargetClicks);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(1500);
        Assert.Equal(EngineActivity.CountdownClicker, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(2000);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        Assert.Equal(1, h.Engine.Status.ClickCount);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        var activities = h.StatusSnapshot().Select(s => s.Activity).ToList();
        Assert.Contains(EngineActivity.CountdownClicker, activities);
        Assert.Contains(EngineActivity.RunningClicker, activities);
        Assert.Equal(EngineActivity.Idle, activities[^1]);
        Assert.True(activities.IndexOf(EngineActivity.CountdownClicker) < activities.IndexOf(EngineActivity.RunningClicker));
    }

    [Fact]
    public void StartDelay_ToggleDuringCountdown_CancelsToIdle_WithNoClicks()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 3, delaySeconds: 2));

        Assert.True(h.Engine.StartClicker());
        h.Time.AdvanceToMs(500);
        Assert.Equal(EngineActivity.CountdownClicker, h.Engine.Status.Activity);

        Assert.False(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(10000);
        Thread.Sleep(10);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(0, h.Engine.Status.ClickCount);
    }

    [Fact]
    public void StartDelay_StopAllDuringCountdown_CancelsToIdle()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 3, delaySeconds: 2));

        Assert.True(h.Engine.StartClicker());
        h.Time.AdvanceToMs(500);
        h.Engine.StopAll();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        h.Time.AdvanceToMs(10000);
        Thread.Sleep(10);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void MissedTicks_AreSkipped_NotBurst()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, clickType: ClickType.Single, repeat: RepeatMode.UntilStopped));

        // Each click takes 250 ms of virtual time, so ticks at 100 and 200 ms are missed.
        h.Injector.AfterInject = e =>
        {
            if (e.Kind == FakeInputKind.MouseUp)
            {
                h.Time.AdvanceBy(250);
            }
        };

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1); // t=0 click, now virtual 250 ms
        h.Time.WaitUntilParked();

        // Next valid tick is 300 ms; 100/200 ms ticks are skipped and nothing fires at 299 ms.
        h.Time.AdvanceToMs(299);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));

        h.Time.AdvanceToMs(300);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 2); // now virtual 550 ms
        h.Time.WaitUntilParked();

        // Next valid tick is 600 ms.
        h.Time.AdvanceToMs(599);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(600);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3); // now virtual 850 ms
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 3);
        h.Time.WaitUntilParked();

        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal(3, h.Engine.Status.ClickCount);

        // No burst after the stop.
        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
    }

    [Fact]
    public void SlowClick_OnTimeClick_IsNotSkipped_WhenClockExactlyEqualsDeadline()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 3));

        // Each click takes exactly 100 ms: the next tick is exactly at "now", so it must still fire.
        int clicks = 0;
        h.Injector.AfterInject = e =>
        {
            if (e.Kind == FakeInputKind.MouseUp)
            {
                clicks++;
                if (clicks < 2)
                {
                    h.Time.AdvanceBy(100);
                }
            }
        };

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) >= 1); // click at 0 ms, then clock advances to 100 ms
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) >= 2); // click at exactly 100 ms (not skipped)
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) >= 2); // clock has advanced to 200 ms
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, h.Engine.Status.ClickCount);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void Clicker_Exclusivity_StartRequestsIgnoredWhileActive_OtherActivitiesRejected()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro("m1", "Macro 1", MacroPlaybackMode.Once, new[] { MacroAction.KeyPressAction(0x41, 0x1E, 0, 10) });
        h.Configure(
            TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.UntilStopped),
            new[] { macro },
            TestConfigs.ControlHotkeys());

        Assert.True(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        int statusCount = h.StatusCount;

        // Start/toggle requests for other activities are ignored and return false.
        Assert.False(h.Engine.StartClicker());
        Assert.False(h.Engine.StartRecording());
        Assert.False(h.Engine.ToggleMacro("m1"));
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);

        // StopMacro and StopRecording do not affect the clicker.
        h.Engine.StopMacro();
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        // Stopping the same activity works.
        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // Toggle from idle starts again.
        Assert.True(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.False(h.Engine.ToggleClicker());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void StatusHandler_CallingEngineMethods_DoesNotDeadlock()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 3));

        h.Engine.StatusChanged += (_, status) =>
        {
            if (status.Activity == EngineActivity.RunningClicker)
            {
                h.Engine.StopClicker();
            }
        };

        Assert.True(h.Engine.StartClicker());
        TestWait.Status(h, EngineActivity.Idle);
        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
    }
}
