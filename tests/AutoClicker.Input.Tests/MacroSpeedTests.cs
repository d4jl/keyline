using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

/// <summary>MacroDefinition.PlaybackSpeed scales all recorded-macro timing by 1 / speed.</summary>
public class MacroSpeedTests
{
    [Fact]
    public void PlaybackSpeed_2x_HalvesDelayHoldWaitAndWheelTiming_AndPreservesOrder()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "fast",
            "Speed 2x",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyPressAction(0x41, 0x1E, delayBeforeMs: 100, holdMs: 40),
                MacroAction.MousePressAction(MouseButtonKind.Left, delayBeforeMs: 60, holdMs: 20),
                MacroAction.WheelAction(120, delayBeforeMs: 50),
                MacroAction.WaitAction(200),
                MacroAction.KeyPressAction(0x42, 0x30, delayBeforeMs: 0, holdMs: 20),
            },
            playbackSpeed: 2.0);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("fast"));
        Assert.Equal("Speed 2x", h.Engine.Status.Detail);

        // Raw 490 ms total -> effective 245 ms.
        // A down 50, up 70; Left down 100, up 110; Wheel 135; B down 235, up 245.
        h.Time.AdvanceToMs(49);
        Assert.Empty(h.Injector.Events);

        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x41, 0x1E), h.Injector.Events[0]);

        h.Time.AdvanceToMs(69);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(70);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x41, 0x1E), h.Injector.Events[1]);

        h.Time.AdvanceToMs(99);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        Assert.Equal((int)MouseButtonKind.Left, h.Injector.Events.First(e => e.Kind == FakeInputKind.MouseDown).Code);

        h.Time.AdvanceToMs(109);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseUp));
        h.Time.AdvanceToMs(110);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);

        // ElapsedMs is real elapsed time while running (110 ms at this point).
        TestWait.Until(() =>
            h.Engine.Status.Activity == EngineActivity.RunningMacro &&
            !h.Engine.Status.IsPaused &&
            Math.Abs(h.Engine.Status.ElapsedMs - 110) < 0.01);

        h.Time.AdvanceToMs(134);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.Wheel));
        h.Time.AdvanceToMs(135);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.Wheel) == 1);
        Assert.Equal(120, h.Injector.Events.First(e => e.Kind == FakeInputKind.Wheel).Delta);

        h.Time.AdvanceToMs(234);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(235);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x42, 0x30), h.Injector.Events.Last(e => e.Kind == FakeInputKind.KeyDown));

        h.Time.AdvanceToMs(244);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(245);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(
            new[]
            {
                FakeInputKind.KeyDown,
                FakeInputKind.KeyUp,
                FakeInputKind.MouseDown,
                FakeInputKind.MouseUp,
                FakeInputKind.Wheel,
                FakeInputKind.KeyDown,
                FakeInputKind.KeyUp,
            },
            h.Injector.Events.Select(e => e.Kind).ToArray());

        h.Time.AdvanceToMs(2000);
        Thread.Sleep(10);
        Assert.Equal(7, h.Injector.Events.Count);
    }

    [Fact]
    public void PlaybackSpeed_0_5x_DoublesActionAndHoldTiming()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "slow",
            "Slow",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyPressAction(0x46, 0x21, delayBeforeMs: 100, holdMs: 20),
                MacroAction.KeyPressAction(0x51, 0x10, delayBeforeMs: 0, holdMs: 40),
            },
            playbackSpeed: 0.5);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.True(h.Engine.ToggleMacro("slow"));

        // F down 200, up 240; Q down 240, up 320.
        h.Time.AdvanceToMs(199);
        Assert.Empty(h.Injector.Events);
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x46, 0x21), h.Injector.Events[0]);

        h.Time.AdvanceToMs(239);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(240);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x46, 0x21), h.Injector.Events[1]);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, 0x51, 0x10), h.Injector.Events[2]);

        h.Time.AdvanceToMs(319);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
        h.Time.AdvanceToMs(320);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, 0x51, 0x10), h.Injector.Events[3]);

        TestWait.Status(h, EngineActivity.Idle);
        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(4, h.Injector.Events.Count);
    }

    [Fact]
    public void PlaybackSpeed_ScalesLoopGap_AndGapIsNotAppliedAfterFinalIteration()
    {
        // 2x: hold 20 -> 10, gap 100 -> 50, cycle 60.
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "fastloop",
                "Fast Loop",
                MacroPlaybackMode.RepeatCount,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
                repeatCount: 2,
                loopGapMs: 100,
                playbackSpeed: 2.0);
            h.Configure(TestConfigs.Clicker(), new[] { macro });

            Assert.True(h.Engine.ToggleMacro("fastloop"));
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
            h.Time.AdvanceToMs(9);
            Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
            h.Time.AdvanceToMs(10);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

            h.Time.AdvanceToMs(59);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
            h.Time.AdvanceToMs(60);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
            h.Time.AdvanceToMs(69);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
            h.Time.AdvanceToMs(70);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

            // Completes at 70 ms: no loop gap after the final iteration (would otherwise be 120 ms).
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(4, h.Injector.Events.Count);
            h.Time.AdvanceToMs(500);
            Thread.Sleep(10);
            Assert.Equal(4, h.Injector.Events.Count);
        }

        // 0.5x: hold 20 -> 40, gap 100 -> 200, cycle 240.
        using (var h = new EngineHarness())
        {
            var macro = TestConfigs.RecordedMacro(
                "slowloop",
                "Slow Loop",
                MacroPlaybackMode.RepeatCount,
                new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 20) },
                repeatCount: 2,
                loopGapMs: 100,
                playbackSpeed: 0.5);
            h.Configure(TestConfigs.Clicker(), new[] { macro });

            Assert.True(h.Engine.ToggleMacro("slowloop"));
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
            h.Time.AdvanceToMs(39);
            Assert.Equal(0, h.Injector.Count(FakeInputKind.KeyUp));
            h.Time.AdvanceToMs(40);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

            h.Time.AdvanceToMs(239);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
            h.Time.AdvanceToMs(240);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
            h.Time.AdvanceToMs(279);
            Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
            h.Time.AdvanceToMs(280);
            TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
            TestWait.Status(h, EngineActivity.Idle);
            Assert.Equal(4, h.Injector.Events.Count);
        }
    }

    [Fact]
    public void PlaybackSpeed_ScalesWait_AndPreservesRepeatCountSemantics()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "repeat",
            "Repeat Fast",
            MacroPlaybackMode.RepeatCount,
            new[]
            {
                MacroAction.WaitAction(100),
                MacroAction.KeyPressAction(0x46, 0x21, 0, 20),
            },
            repeatCount: 3,
            playbackSpeed: 2.0);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        // Effective per iteration: Wait 50 + hold 10 = 60 ms.
        // Downs at 50, 110, 170; ups at 60, 120, 180.
        Assert.True(h.Engine.ToggleMacro("repeat"));
        h.Time.AdvanceToMs(49);
        Assert.Empty(h.Injector.Events);
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(60);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);

        h.Time.AdvanceToMs(109);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(110);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(120);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);

        h.Time.AdvanceToMs(169);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyDown));
        h.Time.AdvanceToMs(170);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 3);
        h.Time.AdvanceToMs(180);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 3);

        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(6, h.Injector.Events.Count);
        Assert.Equal(3, h.Injector.Events.Count(e => e.Kind == FakeInputKind.KeyDown && e.Code == 0x46));
        Assert.Equal(3, h.Injector.Events.Count(e => e.Kind == FakeInputKind.KeyUp && e.Code == 0x46));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
    }

    [Fact]
    public void PlaybackSpeed_LoopUntilStopped_UsesScaledCycle_AndStopReleasesHeldKey()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "loop",
            "Loop Fast",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 100) },
            loopGapMs: 100,
            playbackSpeed: 2.0);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        // Effective: hold 50, gap 50, cycle 100. Downs at 0, 100, 200; ups at 50, 150, ...
        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(150);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        h.Time.AdvanceToMs(200);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 3);

        h.Time.AdvanceToMs(220);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.KeyUp));
        h.Engine.StopMacro();
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.KeyDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.KeyUp));

        h.Time.AdvanceToMs(1000);
        Thread.Sleep(10);
        Assert.Equal(6, h.Injector.Events.Count);
    }

    [Theory]
    [InlineData(2.5)]
    [InlineData(0.4)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void PlaybackSpeed_OutOfRange_IsRejectedWithError(double speed)
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "bad-speed",
            "Bad Speed",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x46, 0x21, 0, 10) },
            playbackSpeed: speed);
        h.Configure(TestConfigs.Clicker(), new[] { macro });

        Assert.False(h.Engine.ToggleMacro("bad-speed"));
        Assert.Equal(EngineActivity.Error, h.Engine.Status.Activity);
        Assert.False(string.IsNullOrWhiteSpace(h.Engine.Status.Message));
        Assert.Empty(h.Injector.Events);
    }
}
