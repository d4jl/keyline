using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>HoldToRun recorded macros: primary/trigger down starts a held run; release finishes the current iteration.</summary>
public class HoldToRunTests
{
    private const int VkF6 = HotkeyDefaults.VkF6;
    private const int ScanF6 = HotkeyDefaults.ScanF6;
    private const int VkF9 = 0x78;
    private const int ScanF9 = 0x43;
    private const int VkF10 = 0x79;
    private const int ScanF10 = 0x44;

    private static int Downs(EngineHarness h) => h.Injector.Count(FakeInputKind.KeyDown);

    private static int Ups(EngineHarness h) => h.Injector.Count(FakeInputKind.KeyUp);

    private static void WaitPaused(EngineHarness h) =>
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningMacro && h.Engine.Status.IsPaused);

    private static void WaitResumed(EngineHarness h) =>
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningMacro && !h.Engine.Status.IsPaused);

    [Fact]
    public void HeldRun_PrimaryDown_RepeatsIterations_WithSpeedAndLoopGap_ReleaseFinishesCurrentIteration()
    {
        using var h = new EngineHarness();
        // Raw: hold 40, loop gap 60; speed 2.0 -> effective hold 20, gap 30, cycle 50.
        var macro = TestConfigs.RecordedMacro(
            "h1",
            "Hold Macro",
            MacroPlaybackMode.Once, // ignored by a held run
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 40) },
            loopGapMs: 60,
            playbackSpeed: 2.0,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h1");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Hold Macro", h.Engine.Status.Detail);
        Assert.False(h.Engine.Status.IsPaused);

        // Iteration 1: down at 0, up at 20 (speed-scaled hold).
        TestWait.Until(() => Downs(h) == 1);
        h.Time.AdvanceToMs(19);
        Assert.Equal(0, Ups(h));
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => Ups(h) == 1);

        // Gap 30 after release -> iteration 2 down at 50, up at 70.
        h.Time.AdvanceToMs(49);
        Assert.Equal(1, Downs(h));
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => Downs(h) == 2);
        h.Time.AdvanceToMs(70);
        TestWait.Until(() => Ups(h) == 2);

        // Iteration 3: down at 100; release the trigger mid-hold at 110.
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => Downs(h) == 3);
        h.Time.AdvanceToMs(110);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());

        // The press in progress must complete and be released; playback stays RunningMacro until then.
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal(2, Ups(h));
        h.Time.AdvanceToMs(119);
        Assert.Equal(2, Ups(h));
        h.Time.AdvanceToMs(120);
        TestWait.Until(() => Ups(h) == 3);

        // Idle immediately after the iteration completes; no loop gap and no fourth iteration.
        TestWait.Status(h, EngineActivity.Idle);
        Assert.False(h.Engine.Status.IsPaused);
        Assert.Equal(3, Downs(h));
        Assert.Equal(3, Ups(h));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(3, Downs(h));
        Assert.Equal(3, Ups(h));
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HeldRun_ReleaseDuringDelay_FinishesRemainingActionsOfIteration_ThenStops()
    {
        using var h = new EngineHarness();
        // A: 0-10; B: delay 50 -> 60-70; C: delay 50 -> 120-130; iteration 130, loop gap 100.
        var macro = TestConfigs.RecordedMacro(
            "h2",
            "Three Actions",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyPressAction(0x41, 0x1E, delayBeforeMs: 0, holdMs: 10),
                MacroAction.KeyPressAction(0x42, 0x30, delayBeforeMs: 50, holdMs: 10),
                MacroAction.KeyPressAction(0x43, 0x2E, delayBeforeMs: 50, holdMs: 10),
            },
            loopGapMs: 100,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h2");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        TestWait.Until(() => Downs(h) == 1); // A down at 0
        h.Time.AdvanceToMs(10);
        TestWait.Until(() => Ups(h) == 1); // A up at 10

        // Release during B's delay at 10 ms: the current iteration must still finish all its actions.
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        h.Time.AdvanceToMs(59);
        Assert.Equal(1, Downs(h));
        h.Time.AdvanceToMs(60);
        TestWait.Until(() => Downs(h) == 2); // B down at 60
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x42, 0x30), h.Injector.Events.Last(e => e.Kind == FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(70);
        TestWait.Until(() => Ups(h) == 2); // B up at 70

        h.Time.AdvanceToMs(119);
        Assert.Equal(2, Downs(h));
        h.Time.AdvanceToMs(120);
        TestWait.Until(() => Downs(h) == 3); // C down at 120
        h.Time.AdvanceToMs(130);
        TestWait.Until(() => Ups(h) == 3); // C up at 130

        // Ends immediately after iteration 1 (no loop gap wait to 230, no second iteration).
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, Downs(h));
        Assert.Equal(3, Ups(h));

        var kinds = h.Injector.Events.Select(e => (e.Kind, e.Code)).ToArray();
        Assert.Equal(
            new (FakeInputKind, int)[]
            {
                (FakeInputKind.KeyDown, 0x41),
                (FakeInputKind.KeyUp, 0x41),
                (FakeInputKind.KeyDown, 0x42),
                (FakeInputKind.KeyUp, 0x42),
                (FakeInputKind.KeyDown, 0x43),
                (FakeInputKind.KeyUp, 0x43),
            },
            kinds);

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
    }

    [Fact]
    public void HeldRun_QuickTap_PlaysOneFullPass_ThenStops()
    {
        using var h = new EngineHarness();
        // A: 0-10; B: delay 30 -> 40-50; iteration 50, loop gap 100.
        var macro = TestConfigs.RecordedMacro(
            "h3",
            "Tap Macro",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyPressAction(0x41, 0x1E, delayBeforeMs: 0, holdMs: 10),
                MacroAction.KeyPressAction(0x42, 0x30, delayBeforeMs: 30, holdMs: 10),
            },
            loopGapMs: 100,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h3");

        // Press and release immediately (quick tap): no time passes between down and up.
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        // At least the current iteration (one full pass) still plays.
        TestWait.Until(() => Downs(h) == 1);
        h.Time.AdvanceToMs(10);
        TestWait.Until(() => Ups(h) == 1);
        h.Time.AdvanceToMs(40);
        TestWait.Until(() => Downs(h) == 2);
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => Ups(h) == 2);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, Downs(h));
        Assert.Equal(2, Ups(h));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HeldRun_PauseResume_ContinuesLoop_AndReleaseDuringGapStopsPromptly()
    {
        using var h = new EngineHarness();
        // hold 20 + gap 50 = cycle 70.
        var macro = TestConfigs.RecordedMacro(
            "h4",
            "Loop Held",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            loopGapMs: 50,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h4");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => Downs(h) == 1); // iteration 1 down at 0
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => Ups(h) == 1); // up at 20; gap wait until 70

        h.Time.AdvanceToMs(40);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);
        Assert.Equal(40, h.Engine.Status.ElapsedMs, 3);

        h.Time.AdvanceToMs(240); // paused 200 ms
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(1, Downs(h));

        Assert.True(h.Engine.ToggleMacroPause());
        WaitResumed(h);
        Assert.Equal(40, h.Engine.Status.ElapsedMs, 3);

        // Remaining gap 30 ms -> iteration 2 down at 270, up at 290.
        h.Time.AdvanceToMs(269);
        Assert.Equal(1, Downs(h));
        h.Time.AdvanceToMs(270);
        TestWait.Until(() => Downs(h) == 2);
        h.Time.AdvanceToMs(290);
        TestWait.Until(() => Ups(h) == 2);

        // Release during the loop gap after iteration 2: stops promptly without starting iteration 3
        // (iteration 3 would otherwise start at fake 340).
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, Downs(h));
        Assert.Equal(2, Ups(h));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);
    }

    [Fact]
    public void HeldRun_ReleaseWhilePaused_EndsPromptlyIdle()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "h5",
            "Pause Release",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            loopGapMs: 50,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h5");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => Downs(h) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => Ups(h) == 1);
        h.Time.AdvanceToMs(40);
        Assert.True(h.Engine.ToggleMacroPause());
        WaitPaused(h);

        h.Time.AdvanceToMs(500); // spend time paused
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(1, Ups(h));

        // Releasing the trigger while paused ends playback promptly and safely (no clock advance needed).
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.Idle);
        Assert.False(h.Engine.Status.IsPaused);
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.Equal(1, Downs(h));
        Assert.Equal(1, Ups(h));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Events.Count);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void HeldRun_ReleaseWhilePausePendingDuringHold_EndsIdleAfterPressReleased_WithoutPausing()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "h6",
            "Pending Pause",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 50) },
            loopGapMs: 50,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h6");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => Downs(h) == 1);

        h.Time.AdvanceToMs(10);
        Assert.True(h.Engine.ToggleMacroPause()); // pause pending while the press finishes
        Assert.False(h.Engine.Status.IsPaused);

        h.Time.AdvanceToMs(20);
        h.Hook.RaiseKeyUp(VkF6, ScanF6); // release while pause is still pending
        Assert.True(h.Engine.WaitForInputDrain());

        h.Time.AdvanceToMs(49);
        Assert.Equal(0, Ups(h));
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => Ups(h) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        Assert.Equal(1, Downs(h));
        Assert.Equal(1, Ups(h));
        Assert.False(h.Engine.ToggleMacroPause());
        Assert.DoesNotContain(h.StatusSnapshot(), s => s.Activity == EngineActivity.RunningMacro && s.IsPaused);
    }

    [Fact]
    public void HeldRun_AutoRepeatIgnored_PressWhileActiveIgnored_ExplicitPlayUsesPlaybackMode()
    {
        // Auto-repeat of the trigger key does not restart or interfere with the held run.
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "h7",
                "Repeat Ignore",
                MacroPlaybackMode.Once,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
                loopGapMs: 100,
                holdToRun: true);
            h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
            h.UseMacro("h7");

            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            TestWait.Until(() => Downs(h) == 1);

            // Auto-repeat key down while held: must not restart, retrigger or stop anything.
            int statusCount = h.StatusCount;
            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            Assert.Equal(statusCount, h.StatusCount);

            h.Time.AdvanceToMs(20);
            TestWait.Until(() => Ups(h) == 1);
            h.Time.AdvanceToMs(120); // iteration 2 down at 120 (cycle 120)
            TestWait.Until(() => Downs(h) == 2);
            h.Time.AdvanceToMs(140);
            TestWait.Until(() => Ups(h) == 2);

            h.Hook.RaiseKeyUp(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(2, Downs(h));
            Assert.Equal(2, Ups(h));

            h.Time.AdvanceToMs(500);
            Thread.Sleep(10);
            Assert.Equal(2, Downs(h));
        }

        // Press while another activity is active is ignored (no latch).
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "h8",
                "Blocked By Clicker",
                MacroPlaybackMode.Once,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 10) },
                holdToRun: true);
            h.Configure(TestConfigs.Clicker(intervalMs: 1000, repeat: RepeatMode.UntilStopped), new[] { macro }, TestConfigs.ControlHotkeys());
            h.UseMacro("h8");

            Assert.True(h.Engine.StartClicker());
            TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);

            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
            Assert.Equal(0, Downs(h));
            h.Hook.RaiseKeyUp(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);
            h.Engine.StopClicker();

            // With the clicker stopped, the next press starts the held run normally.
            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            TestWait.Until(() => Downs(h) == 1);
            h.Time.AdvanceToMs(h.Time.NowMs + 5);
            h.Hook.RaiseKeyUp(VkF6, ScanF6); // release mid-hold
            Assert.True(h.Engine.WaitForInputDrain());
            h.Time.AdvanceToMs(h.Time.NowMs + 5);
            TestWait.Until(() => Ups(h) == 1);
            TestWait.Status(h, EngineActivity.Idle);
        }

        // Explicit ToggleMacro (UI Play) ignores HoldToRun and follows PlaybackMode exactly.
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "h9",
                "Explicit Play",
                MacroPlaybackMode.RepeatCount,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 10) },
                repeatCount: 2,
                loopGapMs: 20,
                holdToRun: true);
            h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
            h.UseMacro("h9");

            Assert.True(h.Engine.ToggleMacro("h9"));
            TestWait.Until(() => Downs(h) == 1);
            h.Time.AdvanceToMs(10);
            TestWait.Until(() => Ups(h) == 1);
            h.Time.AdvanceToMs(30); // cycle 30 (hold 10 + gap 20)
            TestWait.Until(() => Downs(h) == 2);
            h.Time.AdvanceToMs(40);
            TestWait.Until(() => Ups(h) == 2);
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(2, Downs(h));

            // Pressing/releasing the primary while an explicit run is active neither restarts nor latches a stop.
            h.Injector.Clear();
            Assert.True(h.Engine.ToggleMacro("h9"));
            TestWait.Until(() => Downs(h) == 1);
            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            h.Hook.RaiseKeyUp(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            h.Time.AdvanceToMs(h.Time.NowMs + 10);
            TestWait.Until(() => Ups(h) == 1);
            h.Time.AdvanceToMs(h.Time.NowMs + 20);
            TestWait.Until(() => Downs(h) == 2);
            h.Time.AdvanceToMs(h.Time.NowMs + 10);
            TestWait.Until(() => Ups(h) == 2);
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(2, Downs(h));
        }
    }

    [Fact]
    public void HeldRun_StopPaths_F8_StopAll_Emergency_ImmediateStopAndRelease()
    {
        static MacroDefinition CreateMacro() => TestConfigs.RecordedMacro(
            "stop",
            "Stop Macro",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 50) },
            holdToRun: true);

        // F8 (Stop Macro hotkey) mid-hold: immediate abort and release.
        using (var h = new EngineHarness())
        {
            h.Configure(TestConfigs.Clicker(), new[] { CreateMacro() }, TestConfigs.ControlHotkeys());
            h.UseMacro("stop");

            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            TestWait.Until(() => Downs(h) == 1);
            h.Time.AdvanceToMs(20);

            h.Hook.RaiseKeyDown(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(1, Downs(h));
            Assert.Equal(1, Ups(h));
            h.Hook.RaiseKeyUp(HotkeyDefaults.VkF8, HotkeyDefaults.ScanF8);
            h.Hook.RaiseKeyUp(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());

            h.Time.AdvanceToMs(500);
            Thread.Sleep(10);
            Assert.Equal(2, h.Injector.Events.Count);
        }

        // UI StopAll mid-hold.
        using (var h = new EngineHarness())
        {
            h.Configure(TestConfigs.Clicker(), new[] { CreateMacro() }, TestConfigs.ControlHotkeys());
            h.UseMacro("stop");

            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            TestWait.Until(() => Downs(h) == 1);
            h.Time.AdvanceToMs(20);

            h.Engine.StopAll();
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(1, Downs(h));
            Assert.Equal(1, Ups(h));

            h.Hook.RaiseKeyUp(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            h.Time.AdvanceToMs(500);
            Thread.Sleep(10);
            Assert.Equal(2, h.Injector.Events.Count);
        }

        // Emergency Stop (Pause) mid-hold.
        using (var h = new EngineHarness())
        {
            h.Configure(TestConfigs.Clicker(), new[] { CreateMacro() }, TestConfigs.ControlHotkeys());
            h.UseMacro("stop");

            h.Hook.RaiseKeyDown(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
            TestWait.Until(() => Downs(h) == 1);
            h.Time.AdvanceToMs(20);

            h.Hook.RaiseKeyDown(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Equal(1, Downs(h));
            Assert.Equal(1, Ups(h));
            h.Hook.RaiseKeyUp(HotkeyDefaults.VkPause, HotkeyDefaults.ScanPause);
            h.Hook.RaiseKeyUp(VkF6, ScanF6);
            Assert.True(h.Engine.WaitForInputDrain());
        }
    }

    [Fact]
    public void HeldRun_CustomTrigger_DownStarts_ReleaseFinishesIteration_UnrelatedReleaseIgnored_SuspensionAllowsStop()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "h10",
            "Triggered Held",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            loopGapMs: 30,
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF9),
            holdToRun: true);
        var other = TestConfigs.RecordedMacro(
            "other",
            "Other Held",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x51, 0x10, delayBeforeMs: 0, holdMs: 10) },
            trigger: new HotkeyBinding(HotkeyKind.Key, VkF10),
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro, other }, TestConfigs.ControlHotkeys());
        h.UseMacro(); // primary drives nothing; the macro's own trigger starts the held run

        // F9 down starts the held run (cycle: hold 20 + gap 30 = 50).
        h.Hook.RaiseKeyDown(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Triggered Held", h.Engine.Status.Detail);
        TestWait.Until(() => Downs(h) == 1); // iteration 1 down at 0
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => Ups(h) == 1); // up at 20
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => Downs(h) == 2); // iteration 2 down at 50

        // At 60 ms (mid-hold of iteration 2; hold ends at 70):
        h.Time.AdvanceToMs(60);
        // Releasing unrelated keys/buttons and another macro's trigger does not stop this held run.
        h.Hook.RaiseKeyTap(0x47, 0x22);
        h.Hook.RaiseMouseDown(MouseButtonKind.Right);
        h.Hook.RaiseMouseUp(MouseButtonKind.Right);
        h.Hook.RaiseKeyDown(VkF10, ScanF10);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Triggered Held", h.Engine.Status.Detail);
        Assert.Equal(1, Ups(h));
        h.Hook.RaiseKeyUp(VkF10, ScanF10);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

        // Suspending hotkeys does not prevent the physical release of the trigger that started the run.
        h.Engine.IsHotkeySuspended = true;
        h.Hook.RaiseKeyUp(VkF9, ScanF9);
        Assert.True(h.Engine.WaitForInputDrain());

        // Current iteration's hold completes and is released, then Idle (no third iteration at 100).
        h.Time.AdvanceToMs(70);
        TestWait.Until(() => Ups(h) == 2);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(2, Downs(h));
        Assert.Equal(2, Ups(h));

        h.Engine.IsHotkeySuspended = false;
        h.Time.AdvanceToMs(500);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);

        // A different trigger binding can start its own held run once idle again.
        h.Hook.RaiseKeyDown(VkF10, ScanF10);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        Assert.Equal("Other Held", h.Engine.Status.Detail);
        TestWait.Until(() => Downs(h) == 3); // two F presses so far + the new Q press (0x51)
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x51, 0x10), h.Injector.Events[^1]);
        h.Time.AdvanceToMs(505);
        h.Hook.RaiseKeyUp(VkF10, ScanF10);
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(510);
        TestWait.Until(() => Ups(h) == 3);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(6, h.Injector.Events.Count);
    }

    [Fact]
    public void HeldRun_InvalidMacro_SetsError_AndDoesNotLatch()
    {
        using var h = new EngineHarness();
        var invalid = TestConfigs.RecordedMacro(
            "bad",
            "Bad Held",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 0) }, // validator: hold must be >= 1
            holdToRun: true);
        var zeroDuration = TestConfigs.RecordedMacro(
            "zero",
            "Zero Duration",
            MacroPlaybackMode.Once,
            new[] { MacroAction.WheelAction(120) },
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { invalid, zeroDuration }, TestConfigs.ControlHotkeys());
        h.UseMacro("bad");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);

        // Releasing after a failed start leaves the Error untouched (nothing latched).
        int statusCount = h.StatusCount;
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.Equal(statusCount, h.StatusCount);
        h.Engine.ClearError();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);

        // A valid-for-once macro with zero iteration duration cannot be held (would spin forever).
        h.Engine.SetActiveWorkspace(WorkspaceTool.Macro, "zero");
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.Contains("greater than 0", h.Engine.Status.Message);
        Assert.Empty(h.Injector.Events);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        h.Engine.ClearError();

        // Valid held macro starts on the next press.
        var valid = TestConfigs.RecordedMacro(
            "good",
            "Good Held",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 10) },
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { valid }, TestConfigs.ControlHotkeys());
        h.Engine.SetActiveWorkspace(WorkspaceTool.Macro, "good");
        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        TestWait.Until(() => Downs(h) == 1);
        h.Time.AdvanceToMs(h.Time.NowMs + 5);
        h.Hook.RaiseKeyUp(VkF6, ScanF6); // release mid-hold: the press completes, then Idle
        Assert.True(h.Engine.WaitForInputDrain());
        h.Time.AdvanceToMs(h.Time.NowMs + 5);
        TestWait.Until(() => Ups(h) == 1);
        TestWait.Status(h, EngineActivity.Idle);
    }

    [Fact]
    public void HeldRun_MousePrimaryWithModifier_AndMouseTrigger_Variants()
    {
        // Primary = Ctrl + Mouse X1.
        using (var h = new EngineHarness())
        {
            var hotkeys = TestConfigs.ControlHotkeys();
            hotkeys.StartStopClicker = new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X1, HotkeyModifiers.Control);
            var macro = TestConfigs.RecordedMacro(
                "h11",
                "Mouse Primary",
                MacroPlaybackMode.Once,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
                loopGapMs: 40,
                holdToRun: true);
            h.Configure(TestConfigs.Clicker(), new[] { macro }, hotkeys);
            h.UseMacro("h11");

            // Without Ctrl: ignored.
            h.Hook.RaiseMouseDown(MouseButtonKind.X1);
            h.Hook.RaiseMouseUp(MouseButtonKind.X1);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
            Assert.Empty(h.Injector.Events);

            // Ctrl + X1 starts the held run.
            h.Hook.RaiseKeyDown(0xA2);
            h.Hook.RaiseMouseDown(MouseButtonKind.X1);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            TestWait.Until(() => Downs(h) == 1); // iteration 1 down at 0
            // Auto-repeat mouse down while held is filtered.
            h.Hook.RaiseMouseDown(MouseButtonKind.X1);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

            h.Time.AdvanceToMs(20);
            TestWait.Until(() => Ups(h) == 1); // up at 20; gap 40 -> iteration 2 down at 60
            h.Time.AdvanceToMs(60);
            TestWait.Until(() => Downs(h) == 2);
            h.Time.AdvanceToMs(70); // mid-hold of iteration 2 (hold ends at 80)

            // Releasing the modifier first does not stop the held run; releasing X1 does (Kind+Code only).
            h.Hook.RaiseKeyUp(0xA2);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            h.Hook.RaiseMouseUp(MouseButtonKind.X1);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);

            h.Time.AdvanceToMs(80);
            TestWait.Until(() => Ups(h) == 2);
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(2, Downs(h));
            Assert.Equal(2, Ups(h));
        }

        // Macro trigger = Mouse X2 (no modifiers).
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "h12",
                "Mouse Trigger",
                MacroPlaybackMode.Once,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
                loopGapMs: 30,
                trigger: new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.X2),
                holdToRun: true);
            h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
            h.UseMacro();

            h.Hook.RaiseMouseDown(MouseButtonKind.X2);
            Assert.True(h.Engine.WaitForInputDrain());
            Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
            Assert.Equal("Mouse Trigger", h.Engine.Status.Detail);
            TestWait.Until(() => Downs(h) == 1);
            h.Time.AdvanceToMs(20);
            TestWait.Until(() => Ups(h) == 1);

            // Release during the loop gap ends promptly after the completed iteration.
            h.Hook.RaiseMouseUp(MouseButtonKind.X2);
            Assert.True(h.Engine.WaitForInputDrain());
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(1, Downs(h));
            Assert.Equal(1, Ups(h));

            h.Time.AdvanceToMs(300);
            Thread.Sleep(10);
            Assert.Equal(2, h.Injector.Events.Count);
        }
    }

    [Fact]
    public void HeldRun_SwitchingWorkspace_DoesNotStopRun_AndReleaseStillStops()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "h13",
            "Switch Workspace",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 0, holdMs: 20) },
            loopGapMs: 50,
            holdToRun: true);
        h.Configure(TestConfigs.Clicker(), new[] { macro }, TestConfigs.ControlHotkeys());
        h.UseMacro("h13");

        h.Hook.RaiseKeyDown(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        TestWait.Until(() => Downs(h) == 1); // iter 1 down 0
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => Ups(h) == 1); // up 20

        // Switching workspaces does not stop the active held run.
        h.UseAutoClicker();
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(70);
        TestWait.Until(() => Downs(h) == 2); // iter 2 down 70
        h.Time.AdvanceToMs(90);
        TestWait.Until(() => Ups(h) == 2); // up 90
        h.UseNone();
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(140);
        TestWait.Until(() => Downs(h) == 3); // iter 3 down 140

        // Release while in the None workspace still finishes iteration 3 and stops.
        h.Time.AdvanceToMs(150);
        h.Hook.RaiseKeyUp(VkF6, ScanF6);
        Assert.True(h.Engine.WaitForInputDrain());
        Assert.Equal(EngineActivity.RunningMacro, h.Engine.Status.Activity);
        h.Time.AdvanceToMs(160);
        TestWait.Until(() => Ups(h) == 3);
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, Downs(h));
        Assert.Equal(3, Ups(h));

        h.Time.AdvanceToMs(600);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
    }
}
