using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>Click tuning: ClickerConfig.HoldMs and MultiClickGapMs (gap after up, before next pair's down).</summary>
public class ClickHoldTests
{
    private static List<FakeInput> Presses(EngineHarness h) =>
        h.Injector.Events.Where(e => e.Kind is FakeInputKind.MouseDown or FakeInputKind.MouseUp).ToList();

    [Fact]
    public void HoldMs_HoldsButtonForConfiguredTime_ThenReleases_OnEachTick()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 200,
            repeat: RepeatMode.FixedCount,
            repeatCount: 2,
            holdMs: 30));

        Assert.True(h.Engine.StartClicker());

        // Tick 0 at t=0: down immediately, held for 30 ms.
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(29);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(30);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.MouseDown, (int)MouseButtonKind.Left), h.Injector.Events[1]);
        Assert.Equal(new FakeInput(FakeInputKind.MouseUp, (int)MouseButtonKind.Left), h.Injector.Events[2]);

        // Tick 1 at t=200: down at 200, up at 230.
        h.Time.AdvanceToMs(199);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(229);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(230);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 2);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Engine.Status.ClickCount);
        Assert.Equal(230, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseUp));

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(4, Presses(h).Count);
    }

    [Fact]
    public void HoldMs_TripleClick_GapIsWaitedAfterReleaseBeforeNextPress()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 500,
            clickType: ClickType.Triple,
            repeat: RepeatMode.FixedCount,
            repeatCount: 3,
            multiClickGapMs: 50,
            holdMs: 20));

        Assert.True(h.Engine.StartClicker());

        // Pair 1: down 0, up 20. Gap 50 after up -> pair 2 down at 70 (not at 50).
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(19);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);

        h.Time.WaitUntilParked(); // gap wait: 50 ms after the release at 20 -> 70
        h.Time.AdvanceToMs(50);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(69);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(70);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        // Pair 2: hold 20 -> up at 90. Gap -> pair 3 down at 140.
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(89);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(90);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 2);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(139);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(140);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);

        // Pair 3: hold 20 -> up at 160, then FixedCount is complete.
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(159);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(160);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 3);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, h.Engine.Status.ClickCount);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal("MouseMove, MouseDown, MouseUp", string.Join(", ", h.Injector.Events.Take(3).Select(e => e.Kind)));
    }

    [Fact]
    public void HoldMs_TripleClick_FixedCountRemainder_AppliesHoldToRemainingPair()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 400,
            clickType: ClickType.Triple,
            repeat: RepeatMode.FixedCount,
            repeatCount: 4,
            multiClickGapMs: 30,
            holdMs: 10));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

        // Tick 0: pair 1 down 0 / up 10; gap 30 -> pair 2 down 40 / up 50; pair 3 down 80 / up 90.
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 2);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(80);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(90);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 3);

        // Third pair released at 90. Tick 1 at 400 ms: only one click remains.
        h.Time.AdvanceToMs(399);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(400);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 4);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(409);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(410);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 4);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(4, h.Engine.Status.ClickCount);
        Assert.Equal(4, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(4, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void HoldMs_StopDuringHold_ReleasesButton_AndReportsFinalIdle()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 500,
            repeat: RepeatMode.UntilStopped,
            holdMs: 100));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(40);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));

        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal(1, h.Engine.Status.ClickCount);
        Assert.Null(h.Engine.Status.Message);

        var presses = Presses(h);
        Assert.Equal(2, presses.Count);
        Assert.Equal(FakeInputKind.MouseDown, presses[0].Kind);
        Assert.Equal(FakeInputKind.MouseUp, presses[1].Kind);

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(2, Presses(h).Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldMs_StopDuringGapBetweenTriplePairs_LeavesOnlyCompletedPairs()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 500,
            clickType: ClickType.Triple,
            repeat: RepeatMode.UntilStopped,
            multiClickGapMs: 50,
            holdMs: 20));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        h.Time.WaitUntilParked(); // gap wait 50 -> next down would be at 70
        h.Time.AdvanceToMs(60);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));

        h.Engine.StopClicker();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal(1, h.Engine.Status.ClickCount);

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(2, Presses(h).Count);
    }

    [Fact]
    public void HoldMs_InjectorFailureDuringSecondDown_SetsError()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 200,
            repeat: RepeatMode.FixedCount,
            repeatCount: 2,
            holdMs: 50));

        int downs = 0;
        h.Injector.Failure = e =>
        {
            if (e.Kind == FakeInputKind.MouseDown)
            {
                downs++;
                if (downs == 2)
                {
                    return new InvalidOperationException("second down rejected");
                }
            }

            return null;
        };

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        h.Time.AdvanceToMs(200);

        TestWait.Status(h, EngineActivity.Error);
        Assert.Contains("second down rejected", h.Engine.Status.Message);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldMs_InjectorFailureOnRelease_ReportsError()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 200, repeat: RepeatMode.FixedCount, repeatCount: 1, holdMs: 50));
        h.Injector.Failure = e => e.Kind == FakeInputKind.MouseUp
            ? new InvalidOperationException("release rejected")
            : null;

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.WaitUntilParked();
        h.Time.AdvanceToMs(50);

        TestWait.Status(h, EngineActivity.Error);
        Assert.Contains("release rejected", h.Engine.Status.Message);
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(-0.5)]
    public void HoldMs_Negative_IsRejectedWithError(double holdMs)
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 1, holdMs: holdMs));

        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);

        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HoldMs_NaN_IsRejectedWithError()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 1, holdMs: double.NaN));

        Assert.False(h.Engine.StartClicker());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
    }

    [Fact]
    public void HoldMs_FixedDuration_IncludesHoldTime_AndStopsAtDurationBoundary()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 100,
            repeat: RepeatMode.FixedDuration,
            durationSeconds: 0.35,
            holdMs: 40));

        // Ticks at 0, 100, 200, 300 -> clicks held 0-40, 100-140, 200-240, 300-340; duration end at 350.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        for (int i = 0; i < 4; i++)
        {
            if (i > 0)
            {
                h.Time.WaitUntilParked();
                h.Time.AdvanceToMs(i * 100);
                TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == i + 1);
            }

            h.Time.WaitUntilParked();
            h.Time.AdvanceToMs(i * 100 + 40);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == i + 1);
        }

        h.Time.AdvanceToMs(349);
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(350);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(4, h.Engine.Status.ClickCount);
        Assert.Equal(4, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(4, h.Injector.Count(FakeInputKind.MouseUp));
    }
}
