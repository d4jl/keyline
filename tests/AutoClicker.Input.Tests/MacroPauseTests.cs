using System.Diagnostics;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>Recorded macro pause/resume (ToggleMacroPause, EngineStatus.IsPaused).</summary>
public class MacroPauseTests
{
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;

    private static void WaitPaused(EngineHarness h) =>
        TestWait.Until(
            () => h.Engine.Status.Activity == EngineActivity.RunningMacro && h.Engine.Status.IsPaused,
            because: $"expected paused RunningMacro but was {h.Engine.Status.Activity} paused={h.Engine.Status.IsPaused}");

    private static void WaitResumed(EngineHarness h) =>
        TestWait.Until(
            () => h.Engine.Status.Activity == EngineActivity.RunningMacro && !h.Engine.Status.IsPaused,
            because: $"expected running (not paused) RunningMacro but was {h.Engine.Status.Activity} paused={h.Engine.Status.IsPaused}");

    [Fact]
    public void ToggleMacroPause_ReturnsFalse_ForIdleClickerHoldRecordingErrorAndFinishedMacro()
    {
        using var h = new EngineHarness();
        var recorded = TestConfigs.RecordedMacro(
            "m1",
            "Rec",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 10) });
        var hold = TestConfigs.HoldMacro(
            "hold",
            "Hold",
            InputTargetKind.Key,
            0x46,
            0x21,
            intervalMs: 100,
            holdMs: 40,
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9));
        var bad = TestConfigs.RecordedMacro("bad", "Bad", MacroPlaybackMode.Once, Array.Empty<MacroAction>());
        h.Configure(
            TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped),
            new[] { recorded, hold, bad },
            TestConfigs.ControlHotkeys());
        h.UseMacro();

        // Idle.
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Clicker running.
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
        Assert.False(h.Engine.Status.IsPaused);
        h.Engine.StopClicker();

        // Hold-to-repeat active.
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldToRepeat);
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.HoldToRepeat, h.Engine.Status.Activity);
        Assert.False(h.Engine.Status.IsPaused);
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());

        // Recording starts immediately; pause does nothing while recording.
        Assert.True(h.Engine.StartRecording());
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.Recording, h.Engine.Status.Activity);
        Assert.False(h.Engine.Status.IsPaused);
        h.Engine.StopRecording();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // Error state.
        Assert.False(h.Engine.ToggleMacro("bad"));
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        h.Engine.ClearError();

        // Finished macro.
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 10);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Pause_DuringDelay_FreezesRemainingDelay_EmitsNoInput_AndPublishesPromptly()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "delay",
            "DelayMacro",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 100, holdMs: 20) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("delay"));
        h.Time.AdvanceToMs(40);
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.False(h.Engine.Status.IsPaused);
        Assert.Empty(h.Injector.Events);

        // Pause request returns immediately; no clock advance is needed for the paused status to appear.
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);
        TestWait.Until(() => h.StatusSnapshot().Any(s =>
            s.Activity == EngineActivity.RunningMacro && s.IsPaused && Math.Abs(s.ElapsedMs - 40) < 0.01));

        var pausedStatus = h.Engine.Status;
        Assert.Equal("DelayMacro", pausedStatus.Detail);
        Assert.Equal(40, pausedStatus.ElapsedMs, 3);
        Assert.Empty(h.Injector.Events);

        // Live updates stop while paused.
        int statusCount = h.StatusCount;
        Thread.Sleep(25);
        Assert.Equal(statusCount, h.StatusCount);

        // Time passing while paused does not advance playback or emit input.
        h.Time.AdvanceToMs(1040);
        Thread.Sleep(10);
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(40, h.Engine.Status.ElapsedMs, 3);
        Assert.Empty(h.Injector.Events);
        Assert.Equal(statusCount, h.StatusCount);

        // Resume: remaining 60 ms of the delay run from the resume point; active elapsed stays 40.
        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        TestWait.Until(() => h.StatusSnapshot().Any(s =>
            s.Activity == EngineActivity.RunningMacro && !s.IsPaused && Math.Abs(s.ElapsedMs - 40) < 0.01));
        Assert.Equal(40, h.Engine.Status.ElapsedMs, 3);
        Assert.Empty(h.Injector.Events);

        h.Time.AdvanceToMs(1099);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(1100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(1119);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(1120);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Injector.Events.Count);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x46, 0x21), h.Injector.Events[0]);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x46, 0x21), h.Injector.Events[1]);
    }

    [Fact]
    public void Pause_DuringHold_FinishesAndReleasesPress_ThenPausesWithNothingHeld()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "hold",
            "HoldMacro",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 100) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("hold"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.Time.AdvanceToMs(30);
        Assert.True(h.Engine.ToggleMacroPause());

        // The press in progress is finished (held for its full duration) before pausing: no key is held while paused.
        Thread.Sleep(15);
        Assert.False(h.Engine.Status.IsPaused);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(99);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        WaitPaused(h);

        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(100, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal("HoldMacro", h.Engine.Status.Detail);

        // Advance a long time while paused: nothing is emitted.
        h.Time.AdvanceToMs(600);
        Thread.Sleep(10);
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(2, h.Injector.Events.Count);
        Assert.Equal(100, h.Engine.Status.ElapsedMs, 3);

        Assert.True(h.Engine.ToggleMacroPause());
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Injector.Events.Count);

        var snapshot = h.StatusSnapshot();
        int pausedIdx = snapshot.FindIndex(s => s.Activity == EngineActivity.RunningMacro && s.IsPaused);
        int resumedIdx = pausedIdx < 0
            ? -1
            : snapshot.FindIndex(pausedIdx + 1, s => s.Activity == EngineActivity.RunningMacro && !s.IsPaused);
        int idleIdx = snapshot.FindLastIndex(s => s.Activity == EngineActivity.Idle);
        Assert.True(pausedIdx >= 0, "Missing paused status.");
        Assert.True(resumedIdx > pausedIdx, "Missing resumed status after paused status.");
        Assert.True(idleIdx > resumedIdx, "Idle must follow resumed status.");
        Assert.Equal("HoldMacro", snapshot[pausedIdx].Detail);
        Assert.Equal(100, snapshot[pausedIdx].ElapsedMs, 3);
        Assert.Equal("HoldMacro", snapshot[resumedIdx].Detail);
        Assert.Equal(100, snapshot[resumedIdx].ElapsedMs, 3);
    }

    [Fact]
    public void Pause_DuringHold_RemainingHoldUsesPlaybackSpeed()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "holdfast",
            "Hold Fast",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 100) },
            playbackSpeed: 2.0);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("holdfast"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        Assert.True(h.Engine.ToggleMacroPause());

        // Hold is scaled to 50 ms at 2x: released at 50, then paused with elapsed 50.
        h.Time.AdvanceToMs(49);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        WaitPaused(h);
        Assert.Equal(50, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(200);
        Assert.True(h.Engine.ToggleMacroPause());
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void Pause_DuringMousePressHold_ReleasesMouseButtonBeforePausing()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "mousehold",
            "Mouse Hold",
            MacroPlaybackMode.Once,
            new[] { MacroAction.MousePressAction(MouseButtonKind.Left, delayBeforeMs: 0, holdMs: 80) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("mousehold"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(20);
        Assert.True(h.Engine.ToggleMacroPause());

        h.Time.AdvanceToMs(79);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(80);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        WaitPaused(h);

        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.MouseUp));
        Assert.Equal(80, h.Engine.Status.ElapsedMs, 3);

        h.Time.AdvanceToMs(300);
        Assert.Equal(2, h.Injector.Events.Count);
        Assert.True(h.Engine.ToggleMacroPause());
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void Pause_DuringWaitAction_FreezesRemainingWait_ThenContinues()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "wait",
            "WaitMacro",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.WaitAction(100),
                MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 10),
            });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("wait"));
        h.Time.AdvanceToMs(30);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);
        Assert.Equal(30, h.Engine.Status.ElapsedMs, 3);

        h.Time.AdvanceToMs(530);
        Assert.Empty(h.Injector.Events);
        Assert.True(h.Engine.Status.IsPaused);

        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        Assert.Equal(30, h.Engine.Status.ElapsedMs, 3);

        // Remaining wait is 70 ms (100 - 30): ends at fake 600.
        h.Time.AdvanceToMs(599);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(600);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(610);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        Assert.Equal(2, h.Injector.Events.Count);
    }

    [Fact]
    public void Pause_DuringLoopGap_FreezesGap_AndPreservesIterations()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "gap",
            "GapMacro",
            MacroPlaybackMode.RepeatCount,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 10) },
            repeatCount: 2,
            loopGapMs: 100);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("gap"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        // Iteration 1 finished at 10 ms; the 100 ms loop gap would end at 110 ms.
        h.Time.AdvanceToMs(60);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);
        Assert.Equal(60, h.Engine.Status.ElapsedMs, 3);

        h.Time.AdvanceToMs(1060); // paused for 1000 ms
        Thread.Sleep(10);
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(60, h.Engine.Status.ElapsedMs, 3);

        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        Assert.Equal(60, h.Engine.Status.ElapsedMs, 3);

        // Remaining gap is 50 ms: iteration 2 starts at 1060 + 50 = 1110.
        h.Time.AdvanceToMs(1109);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(1110);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(1120);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        TestWait.Status(h, EngineActivity.Idle);

        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(3000);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);
    }

    [Fact]
    public void Pause_DuringRepeatCount_PreservesCount_AndGapIsNotAppliedAfterFinalIteration()
    {
        using var h = new EngineHarness();
        // Cycle 30 ms (hold 10 + gap 20); 3 iterations: presses at 0, 30, 60.
        var macro = TestConfigs.RecordedMacro(
            "rep",
            "Repeat",
            MacroPlaybackMode.RepeatCount,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 10) },
            repeatCount: 3,
            loopGapMs: 20);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("rep"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        // Pause mid-hold of iteration 1 at 5 ms: hold finishes at 10, releases, then pauses.
        h.Time.AdvanceToMs(5);
        Assert.True(h.Engine.ToggleMacroPause());
        h.Time.AdvanceToMs(10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        WaitPaused(h);
        Assert.Equal(10, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));

        h.Time.AdvanceToMs(110); // paused 100 ms
        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        Assert.Equal(10, h.Engine.Status.ElapsedMs, 3);

        // Shift = 100 ms: iteration 2 at 130..140, iteration 3 at 160..170.
        h.Time.AdvanceToMs(129);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(130);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(140);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        h.Time.AdvanceToMs(159);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(160);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 3);
        h.Time.AdvanceToMs(170);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 3);

        // Completes at 170: the 20 ms loop gap is not applied after the final iteration.
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(6, h.Injector.Events.Count);

        h.Time.AdvanceToMs(300);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Pause_DuringLoopUntilStopped_ContinuesLoopAfterResume_AndStopReleases()
    {
        using var h = new EngineHarness();
        // Cycle 70 ms (hold 20 + gap 50).
        var macro = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            loopGapMs: 50);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        h.Time.AdvanceToMs(40);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);
        Assert.Equal(40, h.Engine.Status.ElapsedMs, 3);

        h.Time.AdvanceToMs(540); // paused 500 ms
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        Assert.Equal(40, h.Engine.Status.ElapsedMs, 3);

        // Iteration 2 down at 570, up at 590; iteration 3 down at 640.
        h.Time.AdvanceToMs(569);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(570);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(590);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        h.Time.AdvanceToMs(639);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(640);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 3);

        // Stop mid-hold: the key is released and nothing else happens.
        h.Time.AdvanceToMs(650);
        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(1500);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
    }

    [Fact]
    public void Stop_WhilePaused_UIStopAndStopAll_EndIdlePromptly()
    {
        // UI StopMacro while paused (long wait, no input held).
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "long",
                "Long Wait",
                MacroPlaybackMode.Once,
                new[]
                {
                    MacroAction.WaitAction(1000),
                    MacroAction.KeyPressAction(0x46, 0x21, 0, 10),
                });
            h.Configure(TestConfigs.Clicker(), new[] { macro });

            Assert.True(h.Engine.ToggleMacro("long"));
            h.Time.AdvanceToMs(100);
            Assert.True(h.Engine.ToggleMacroPause());
            WaitPaused(h);
            Assert.Equal(100, h.Engine.Status.ElapsedMs, 3);

            var sw = Stopwatch.StartNew();
            h.Engine.StopMacro();
            sw.Stop();
            Assert.True(sw.ElapsedMilliseconds < 1000, $"StopMacro while paused took {sw.ElapsedMilliseconds} ms.");
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Empty(h.Injector.Events);
            Assert.False(h.Engine.ToggleMacroPause());

            h.Time.AdvanceToMs(5000);
            Thread.Sleep(10);
            Assert.Empty(h.Injector.Events);
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        }

        // StopAll while paused between actions.
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "stopall",
                "Two Keys",
                MacroPlaybackMode.Once,
                new[]
                {
                    MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20),
                    MacroAction.KeyPressAction(0x47, 0x22, delayBeforeMs: 500, holdMs: 20),
                });
            h.Configure(TestConfigs.Clicker(), new[] { macro });

            Assert.True(h.Engine.ToggleMacro("stopall"));
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
            h.Time.AdvanceToMs(20);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
            h.Time.AdvanceToMs(100);
            Assert.True(h.Engine.ToggleMacroPause());
            WaitPaused(h);
            Assert.Equal(100, h.Engine.Status.ElapsedMs, 3);

            h.Engine.StopAll();
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(2, h.Injector.Events.Count);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
            Assert.False(h.Engine.ToggleMacroPause());

            h.Time.AdvanceToMs(3000);
            Thread.Sleep(10);
            Assert.Equal(2, h.Injector.Events.Count);
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        }
    }

    [Fact]
    public void Hotkeys_WorkWhilePaused_F8EmergencyAndSameTriggerStop()
    {
        // F8 Stop Macro while paused.
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "hot",
                "Hot",
                MacroPlaybackMode.Once,
                new[]
                {
                    MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20),
                    MacroAction.WaitAction(500),
                });
            h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
            h.UseMacro();

            Assert.True(h.Engine.ToggleMacro("hot"));
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
            h.Time.AdvanceToMs(20);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
            h.Time.AdvanceToMs(100);
            Assert.True(h.Engine.ToggleMacroPause());
            WaitPaused(h);

            h.Hook.RaiseKeyDown(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
            h.Hook.RaiseKeyUp(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(2, h.Injector.Events.Count);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
            Assert.False(h.Engine.ToggleMacroPause());

            // Emergency Stop (Pause) while paused.
            Assert.True(h.Engine.ToggleMacro("hot"));
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
            h.Time.AdvanceToMs(h.Time.NowMs + 20);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
            h.Time.AdvanceToMs(h.Time.NowMs + 80);
            Assert.True(h.Engine.ToggleMacroPause());
            WaitPaused(h);

            h.Hook.RaiseKeyDown(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
            h.Hook.RaiseKeyUp(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(4, h.Injector.Events.Count);
        }

        // Same macro trigger stops playback while paused; releasing the trigger does not.
        using (var h = new EngineHarness())
        {
            var trigger = new HotkeyBinding(HotkeyKind.Key, VkF9);
            var macro = TestConfigs.RecordedMacro(
                "trig",
                "Triggered",
                MacroPlaybackMode.LoopUntilStopped,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
                trigger: trigger);
            h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
            h.UseMacro();

            h.Hook.RaiseKeyDown(VkF9, ScanF9);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

            h.Time.AdvanceToMs(10);
            Assert.True(h.Engine.ToggleMacroPause());
            h.Time.AdvanceToMs(20);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
            WaitPaused(h);
            Assert.Equal(20, h.Engine.Status.ElapsedMs, 3);

            // Releasing the trigger key does not resume or stop recorded playback.
            h.Hook.RaiseKeyUp(VkF9, ScanF9);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            Assert.True(h.Engine.Status.IsPaused);

            // Tapping the trigger again stops the paused macro.
            h.Hook.RaiseKeyDown(VkF9, ScanF9);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
            h.Hook.RaiseKeyUp(VkF9, ScanF9);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        }
    }

    [Fact]
    public void ToggleMacro_WhilePaused_OtherIdIgnored_SameIdStops()
    {
        using var h = new EngineHarness();
        var loop = TestConfigs.RecordedMacro(
            "m1",
            "Loop One",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            loopGapMs: 100);
        var other = TestConfigs.RecordedMacro(
            "m2",
            "Other",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x51, 0x10, delayBeforeMs: 0, holdMs: 10) });
        h.Configure(TestConfigs.Clicker(), new[] { loop, other });

        Assert.True(h.Engine.ToggleMacro("m1"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        h.Time.AdvanceToMs(40);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);

        // Another macro cannot start while the active one is paused.
        Assert.False(h.Engine.ToggleMacro("m2"));
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal("Loop One", h.Engine.Status.Detail);

        // Toggling the same macro stops playback.
        Assert.False(h.Engine.ToggleMacro("m1"));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.False(h.Engine.Status.IsPaused);
        Assert.False(h.Engine.ToggleMacroPause());

        h.Time.AdvanceToMs(500);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void ElapsedMs_ExcludesPausedDuration_AndLiveStatusReportsActiveElapsed()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "elapsed",
            "Elapsed",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyPressAction(0x46, 0x21, 0, 20),
                MacroAction.KeyPressAction(0x47, 0x22, 80, 20),
                MacroAction.KeyPressAction(0x48, 0x23, 0, 20),
                MacroAction.KeyPressAction(0x49, 0x17, 20, 20),
            });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        // Base timings: F 0-20; G 100-120; H 120-140; I 160-180.
        Assert.True(h.Engine.ToggleMacro("elapsed"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        // Pause during G's delay at active elapsed 50 ms.
        h.Time.AdvanceToMs(50);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);
        Assert.Equal(50, h.Engine.Status.ElapsedMs, 3);

        // Spend 1000 ms paused.
        h.Time.AdvanceToMs(1050);
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(50, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));

        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        Assert.Equal(50, h.Engine.Status.ElapsedMs, 3);

        // Shifted schedule (+1000 ms): G down 1100, G up/H down 1120, H up 1140, I down 1160, I up 1180.
        h.Time.AdvanceToMs(1100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(1120);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 3);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        h.Time.AdvanceToMs(1140);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 3);
        h.Time.AdvanceToMs(1160);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 4);
        h.Time.AdvanceToMs(1180);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 4);

        TestWait.Status(h, EngineActivity.Idle);

        var snapshot = h.StatusSnapshot();
        var paused = snapshot.Where(s => s.Activity == EngineActivity.RunningMacro && s.IsPaused).ToList();
        Assert.Single(paused);
        Assert.Equal(50, paused[0].ElapsedMs, 3);

        var resumed = snapshot.First(s => s.Activity == EngineActivity.RunningMacro && !s.IsPaused && Math.Abs(s.ElapsedMs - 50) < 0.01);
        Assert.Equal("Elapsed", resumed.Detail);

        // Live status after I's release at fake 1180: active elapsed is 1180 - 1000 = 180 ms.
        Assert.Contains(snapshot, s =>
            s.Activity == EngineActivity.RunningMacro &&
            !s.IsPaused &&
            Math.Abs(s.ElapsedMs - 180) < 0.01);

        // No status anywhere reports the raw wall time 1180 ms for the running macro.
        Assert.DoesNotContain(snapshot, s => s.Activity == EngineActivity.RunningMacro && s.ElapsedMs > 250);
    }

    [Fact]
    public void PauseAndResume_NearNaturalCompletion_DoesNotDeadlock_AndEndsIdle()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "last",
            "Last Press",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 50) });
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("last"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(40);
        Assert.True(h.Engine.ToggleMacroPause());

        // Hold finishes at 50, releases, then pauses (playback does not complete while a pause is pending).
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        WaitPaused(h);
        Assert.Equal(50, h.Engine.Status.ElapsedMs, 3);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(250);
        Assert.True(h.Engine.ToggleMacroPause());
        TestWait.Status(h, EngineActivity.Idle);
        Assert.False(h.Engine.ToggleMacroPause());

        var snapshot = h.StatusSnapshot();
        int pausedIdx = snapshot.FindIndex(s => s.Activity == EngineActivity.RunningMacro && s.IsPaused);
        int resumedIdx = snapshot.FindIndex(pausedIdx + 1, s => s.Activity == EngineActivity.RunningMacro && !s.IsPaused);
        int idleIdx = snapshot.FindLastIndex(s => s.Activity == EngineActivity.Idle);
        Assert.True(pausedIdx >= 0 && resumedIdx > pausedIdx && idleIdx > resumedIdx);
        Assert.Equal(2, h.Injector.Events.Count);

        // Further pause calls after completion do nothing.
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void RepeatedPauseResume_DoesNotDeadlock_AndEndsIdle()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "waits",
            "Waits",
            MacroPlaybackMode.RepeatCount,
            new[] { MacroAction.WaitAction(2) },
            repeatCount: 5);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("waits"));

        int guard = 0;
        while (h.Engine.Status.Activity == EngineActivity.RunningMacro && guard++ < 200)
        {
            if (!h.Engine.ToggleMacroPause())
            {
                break; // playback finished before the pause request was accepted
            }

            bool becamePausedOrIdle = false;
            for (int k = 0; k < 100; k++)
            {
                if (h.Engine.Status.Activity != EngineActivity.RunningMacro || h.Engine.Status.IsPaused)
                {
                    becamePausedOrIdle = true;
                    break;
                }

                Thread.Sleep(1);
            }

            Assert.True(becamePausedOrIdle);
            if (h.Engine.Status.Activity != EngineActivity.RunningMacro)
            {
                break;
            }

            Assert.True(h.Engine.Status.IsPaused);
            h.Time.AdvanceBy(3);
            Assert.True(h.Engine.ToggleMacroPause());
            for (int k = 0; k < 100; k++)
            {
                if (h.Engine.Status.Activity != EngineActivity.RunningMacro || !h.Engine.Status.IsPaused)
                {
                    break;
                }

                Thread.Sleep(1);
            }

            h.Time.AdvanceToMs(h.Time.NowMs + 1);
        }

        TestWait.Status(h, EngineActivity.Idle);
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Empty(h.Injector.Events);
    }
}
