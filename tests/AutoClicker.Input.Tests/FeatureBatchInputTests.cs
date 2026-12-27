using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Input.Tests.Fakes;

namespace AutoClicker.Input.Tests;

public class FeatureBatchInputTests
{
    private const int VkPauseResume = 0x79; // F10
    private const int ScanPauseResume = 0x44;
    private const int VkProfileSwitch = 0x7A; // F11
    private const int ScanProfileSwitch = 0x57;

    private static HotkeySettings HotkeysWithPauseAndSwitch()
    {
        var hotkeys = TestConfigs.ControlHotkeys();
        hotkeys.PauseResume = new HotkeyBinding(HotkeyKind.Key, VkPauseResume);
        hotkeys.ProfileSwitch = new HotkeyBinding(HotkeyKind.Key, VkProfileSwitch);
        return hotkeys;
    }

    [Fact]
    public void Clicker_KeyboardTarget_SendsKeyDownUpOnInterval_NoMouse()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(
            intervalMs: 100,
            repeat: RepeatMode.FixedCount,
            repeatCount: 2,
            holdMs: 30,
            targetKind: ClickerTargetKind.Key,
            keyCode: HotkeyDefaults.VkF,
            keyScanCode: HotkeyDefaults.ScanF));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(30);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(130);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 2);
        TestWait.Status(h, EngineActivity.Idle);

        Assert.Equal(2, h.Engine.Status.ClickCount);
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(0, h.Injector.Count(FakeInputKind.MouseMove));
        Assert.All(h.Injector.Events.Where(e => e.Kind is FakeInputKind.KeyDown or FakeInputKind.KeyUp), e =>
        {
            Assert.Equal(HotkeyDefaults.VkF, e.Code);
            Assert.Equal(HotkeyDefaults.ScanF, e.ScanCode);
        });
    }

    [Fact]
    public void Clicker_X2ButtonTarget_ClicksX2()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.FixedCount, repeatCount: 2, button: MouseButtonKind.X2));

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);
        TestWait.Status(h, EngineActivity.Idle);

        Assert.All(h.Injector.Events.Where(e => e.Kind == FakeInputKind.MouseDown), e => Assert.Equal((int)MouseButtonKind.X2, e.Code));
    }

    [Fact]
    public void Clicker_PauseAndResume_FreezesScheduleAndExcludesPausedTime()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.UntilStopped));
        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Time.AdvanceToMs(100);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 2);

        Assert.True(h.Engine.TogglePause());
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningClicker && h.Engine.Status.IsPaused);
        Assert.Equal(100, h.Engine.Status.ElapsedMs, 1);

        h.Time.AdvanceToMs(600);
        Thread.Sleep(20);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.True(h.Engine.Status.IsPaused);
        Assert.Equal(100, h.Engine.Status.ElapsedMs, 1);

        Assert.True(h.Engine.TogglePause());
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningClicker && !h.Engine.Status.IsPaused);

        // Next tick base deadline 200 ms + 500 ms paused = 700 ms.
        h.Time.AdvanceToMs(699);
        Thread.Sleep(10);
        Assert.Equal(2, h.Injector.Count(FakeInputKind.MouseDown));
        h.Time.AdvanceToMs(700);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 3);
        Assert.Equal(EngineActivity.RunningClicker, h.Engine.Status.Activity);

        h.Engine.StopClicker();
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseDown));
        Assert.Equal(3, h.Injector.Count(FakeInputKind.MouseUp));
    }

    [Fact]
    public void GlobalPauseResumeHotkey_PausesAndResumesClickerAndMacro()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "loop",
            "Loop",
            MacroPlaybackMode.LoopUntilStopped,
            new[] { MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 0, 20) },
            loopGapMs: 100);
        h.Configure(TestConfigs.Clicker(intervalMs: 100, repeat: RepeatMode.UntilStopped), new[] { macro }, HotkeysWithPauseAndSwitch());
        h.UseMacro();

        Assert.True(h.Engine.StartClicker());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        h.Hook.RaiseKeyTap(VkPauseResume, ScanPauseResume);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningClicker && h.Engine.Status.IsPaused);
        h.Hook.RaiseKeyTap(VkPauseResume, ScanPauseResume);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningClicker && !h.Engine.Status.IsPaused);
        h.Engine.StopClicker();
        TestWait.Status(h, EngineActivity.Idle);

        // Same hotkey pauses/resumes recorded macro playback.
        h.Injector.Clear();
        Assert.True(h.Engine.ToggleMacro("loop"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        h.Hook.RaiseKeyTap(VkPauseResume, ScanPauseResume);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningMacro && h.Engine.Status.IsPaused);
        h.Hook.RaiseKeyTap(VkPauseResume, ScanPauseResume);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Engine.Status.Activity == EngineActivity.RunningMacro && !h.Engine.Status.IsPaused);
        h.Engine.StopAll();
        TestWait.Status(h, EngineActivity.Idle);
    }

    [Fact]
    public void ProfileSwitchHotkey_RaisesProfileSwitchRequested()
    {
        using var h = new EngineHarness();
        h.Configure(TestConfigs.Clicker(), Array.Empty<MacroDefinition>(), HotkeysWithPauseAndSwitch());
        int count = 0;
        h.Engine.ProfileSwitchRequested += (_, _) => Interlocked.Increment(ref count);

        h.Hook.RaiseKeyTap(VkProfileSwitch, ScanProfileSwitch);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => Volatile.Read(ref count) == 1);
        Assert.Equal(EngineActivity.Idle, h.Engine.Status.Activity);
    }

    [Fact]
    public void Macro_MultipleTriggers_AllPlayTheMacro()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "multi",
            "Multi",
            MacroPlaybackMode.Once,
            new[] { MacroAction.KeyPressAction(0x58, 0x2D, 0, 10) },
            trigger: new HotkeyBinding(HotkeyKind.Key, 0x78));
        macro.AdditionalTriggers.Add(HotkeyDefaults.Mouse(MouseButtonKind.X2));
        macro.AdditionalTriggers.Add(new HotkeyBinding(HotkeyKind.Key, 0x7B));
        h.Configure(TestConfigs.Clicker(), new[] { macro }, HotkeysWithPauseAndSwitch());
        h.UseMacro();

        h.Hook.RaiseMouseTap(MouseButtonKind.X2);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(10);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);

        h.Injector.Clear();
        h.Hook.RaiseKeyTap(0x7B, 0x5A);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        TestWait.Status(h, EngineActivity.Idle);
    }

    [Fact]
    public void HoldKeyMacro_HoldsTargetWhileTriggerHeld_AndReleasesOnReleaseOrStop()
    {
        using var h = new EngineHarness();
        var macro = new MacroDefinition
        {
            Id = "holdkey",
            Name = "Hold Shift",
            Type = MacroType.HoldKey,
            HoldKey = new HoldKeyConfig { TargetKind = InputTargetKind.Key, Code = HotkeyDefaults.VkLShift, ScanCode = HotkeyDefaults.ScanLShift },
            Trigger = new HotkeyBinding(HotkeyKind.Key, 0x7B),
        };
        h.Configure(TestConfigs.Clicker(), new[] { macro }, HotkeysWithPauseAndSwitch());
        h.UseMacro();

        h.Hook.RaiseKeyDown(0x7B, 0x5A);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.HoldKey);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift), h.Injector.Events[0]);

        h.Hook.RaiseKeyUp(0x7B, 0x5A);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Status(h, EngineActivity.Idle);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyUp) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyUp, HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift), h.Injector.Events[1]);

        // Explicit Stop Macro releases the held key too.
        h.Injector.Clear();
        h.Hook.RaiseKeyDown(0x7B, 0x5A);
        Assert.True(h.Engine.WaitForInputDrain());
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        h.Engine.StopMacro();
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
    }

    [Fact]
    public void Macro_OverlappingKeyDownUpAndFixedCoordinateMouseAction_PlayInOrder()
    {
        using var h = new EngineHarness();
        var fixedClick = MacroAction.MousePressAction(MouseButtonKind.Right, 20, 20);
        fixedClick.HasFixedPoint = true;
        fixedClick.FixedX = 50;
        fixedClick.FixedY = 60;
        var macro = TestConfigs.RecordedMacro(
            "combo",
            "Combo",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyDownAction(HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift),
                fixedClick,
                MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 10, 10),
                MacroAction.KeyUpAction(HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift, 5),
            });
        h.Configure(TestConfigs.Clicker(), new[] { macro }, HotkeysWithPauseAndSwitch());

        Assert.True(h.Engine.ToggleMacro("combo"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);
        Assert.Equal(new FakeInput(FakeInputKind.KeyDown, HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift), h.Injector.Events[0]);

        h.Time.AdvanceToMs(20);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseDown) == 1);
        var events = h.Injector.Events;
        var move = events.Single(e => e.Kind == FakeInputKind.MouseMove);
        Assert.Equal(50, move.X);
        Assert.Equal(60, move.Y);
        Assert.Equal((int)MouseButtonKind.Right, events.Single(e => e.Kind == FakeInputKind.MouseDown).Code);

        h.Time.AdvanceToMs(40);
        TestWait.Until(() => h.Injector.Count(FakeInputKind.MouseUp) == 1);
        h.Time.AdvanceToMs(50);
        TestWait.Until(() => h.Injector.Events.Count(e => e.Kind == FakeInputKind.KeyDown) == 2);
        h.Time.AdvanceToMs(60);
        TestWait.Until(() => h.Injector.Events.Count(e => e.Kind == FakeInputKind.KeyUp) == 1);
        h.Time.AdvanceToMs(65);
        TestWait.Status(h, EngineActivity.Idle);

        events = h.Injector.Events;
        Assert.Equal(7, events.Count);
        Assert.Equal(FakeInputKind.KeyDown, events[0].Kind);
        Assert.Equal(HotkeyDefaults.VkLShift, events[0].Code);
        Assert.Equal(FakeInputKind.MouseMove, events[1].Kind);
        Assert.Equal(FakeInputKind.MouseDown, events[2].Kind);
        Assert.Equal(FakeInputKind.MouseUp, events[3].Kind);
        Assert.Equal(FakeInputKind.KeyDown, events[4].Kind);
        Assert.Equal(HotkeyDefaults.VkF, events[4].Code);
        Assert.Equal(FakeInputKind.KeyUp, events[5].Kind);
        Assert.Equal(HotkeyDefaults.VkF, events[5].Code);
        Assert.Equal(FakeInputKind.KeyUp, events[6].Kind);
        Assert.Equal(HotkeyDefaults.VkLShift, events[6].Code);
    }

    [Fact]
    public void StoppingMacroWhileKeyDownReleasesHeldKey()
    {
        using var h = new EngineHarness();
        var macro = TestConfigs.RecordedMacro(
            "hold",
            "Hold",
            MacroPlaybackMode.Once,
            new[]
            {
                MacroAction.KeyDownAction(HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift),
                MacroAction.WaitAction(5000),
                MacroAction.KeyUpAction(HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift),
            });
        h.Configure(TestConfigs.Clicker(), new[] { macro }, HotkeysWithPauseAndSwitch());
        Assert.True(h.Engine.ToggleMacro("hold"));
        TestWait.Until(() => h.Injector.Count(FakeInputKind.KeyDown) == 1);

        h.Engine.StopMacro();
        TestWait.Status(h, EngineActivity.Idle);
        Assert.Equal(1, h.Injector.Count(FakeInputKind.KeyUp));
    }
}
