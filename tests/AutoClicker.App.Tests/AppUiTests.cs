using System.IO;
using System.Runtime.ExceptionServices;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;
using AutoClicker.Core.Services;

namespace AutoClicker.App.Tests;

public class AppUiTests
{
    private sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "KeylineAppTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void Views_InitializeFromAppResources_WithoutXamlErrors()
    {
        RunOnSta(() =>
        {
            if (System.Windows.Application.Current is null)
            {
                var app = new AutoClicker.App.App();
                app.InitializeComponent();
            }

            var clicker = new AutoClicker.App.Views.ClickerView();
            var macro = new AutoClicker.App.Views.MacroView();
            var settings = new AutoClicker.App.Views.SettingsView();
            var hud = new AutoClicker.App.MiniHudWindow();

            Assert.NotNull(clicker.Content);
            Assert.NotNull(macro.Content);
            Assert.NotNull(settings.Content);
            Assert.NotNull(hud.Content);
            hud.CloseForExit();
        });
    }

    [Fact]
    public void HudPlacement_SnapsResizesAndClampsToVirtualScreen()
    {
        var bounds = new HudScreenRect(0, 0, 1920, 1080);
        var initial = HudPlacement.ResolveInitialPosition(null, null, 316, 128, bounds, bounds);
        Assert.Equal(1920 - 316 - HudPlacement.DefaultMargin, initial.Left);
        Assert.Equal(HudPlacement.DefaultMargin, initial.Top);

        var snapped = HudPlacement.SnapAndClamp(20, 30, 300, 100, bounds);
        Assert.Equal((0.0, 0.0), snapped);

        var resized = HudPlacement.RepositionForResize(1604, 16, 316, 128, 316, 166, bounds);
        Assert.Equal(1604.0, resized.Left);
        Assert.Equal(16.0, resized.Top);
    }

    [Fact]
    public void MiniHudSettings_PersistAcrossReload_FromSettingsViewModel()
    {
        RunOnSta(() =>
        {
            using var temp = new TempDir();
            var store = new AppDataStore(temp.Path);
            var engine = new FakeAutomationEngine();
            var profiles = ProfileFactory.CreateSeedProfiles();
            var vm = new MainViewModel(engine, store, new AppSettings(), profiles, persistenceEnabled: true, startupProblem: null);
            try
            {
                vm.Preferences.ShowMiniHud = true;
                vm.Preferences.ShowHudCounter = false;
                vm.Preferences.ShowHudTimer = true;
                vm.Preferences.ShowHudGraph = true;
                vm.Preferences.ShowHudBadge = false;

                Assert.True(vm.HudShowTimer);
                Assert.True(vm.HudShowGraph);
                Assert.False(vm.HudShowCounter);
                Assert.False(vm.HudShowBadge);

                var reloaded = store.LoadSettings();
                Assert.True(reloaded.ShowMiniHud);
                Assert.False(reloaded.ShowHudCounter);
                Assert.True(reloaded.ShowHudTimer);
                Assert.True(reloaded.ShowHudGraph);
                Assert.False(reloaded.ShowHudBadge);
            }
            finally
            {
                vm.Dispose();
            }
        });
    }

    [Fact]
    public void ClickerAndMacroViewModels_DriveEngineConfigAndEditingCommands()
    {
        RunOnSta(() =>
        {
            using var temp = new TempDir();
            var store = new AppDataStore(temp.Path);
            var engine = new FakeAutomationEngine();
            var profiles = ProfileFactory.CreateSeedProfiles().ToList();
            var defaultProfile = profiles[0];
            var click = MacroAction.MousePressAction(MouseButtonKind.Left, 0, 40);
            var keyPress = MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 0, 40);
            var recorded = new MacroDefinition
            {
                Id = "uimacro",
                Name = "UI Macro",
                Type = MacroType.Recorded,
                PlaybackMode = MacroPlaybackMode.Once,
                Actions = new List<MacroAction> { click, keyPress },
            };
            defaultProfile.Macros.Add(recorded);
            var settings = new AppSettings { ActiveProfileId = defaultProfile.Id, LastSelectedMacroId = recorded.Id };

            var vm = new MainViewModel(engine, store, settings, profiles, persistenceEnabled: true, startupProblem: null);
            try
            {
                // Clicker: X2 target, keyboard presser target + key capture.
                vm.Clicker.IsX2 = true;
                Assert.Equal(MouseButtonKind.X2, engine.ConfiguredClicker!.MouseButton);

                vm.Clicker.IsKeyTarget = true;
                Assert.Equal(ClickerTargetKind.Key, engine.ConfiguredClicker!.TargetKind);
                Assert.True(vm.Clicker.IsCapturingKey is false);
                vm.Clicker.BeginKeyCapture();
                Assert.True(vm.Clicker.IsCapturingKey);
                vm.Clicker.ApplyCapturedKey(HotkeyDefaults.VkQ);
                Assert.Equal(HotkeyDefaults.VkQ, engine.ConfiguredClicker!.KeyCode);
                Assert.False(vm.Clicker.IsCapturingKey);
                vm.Clicker.BeginKeyCapture();
                vm.Clicker.ApplyCapturedKey(0xA2); // Left Ctrl
                Assert.Equal(0xA2, engine.ConfiguredClicker!.KeyCode);
                Assert.Equal(0x1D, engine.ConfiguredClicker!.KeyScanCode);
                Assert.Equal("Left Ctrl", vm.Clicker.KeyFieldText);

                // Macro: fixed-point apply, modifier key capture, add trigger, create hold-key macro.
                var actionVm = vm.Macro.Actions[0];
                Assert.True(actionVm.IsMousePress);
                vm.Macro.ApplyPickedFixedPoint(actionVm, new CursorPoint(321, 432));
                Assert.True(actionVm.Action.HasFixedPoint);
                Assert.Equal(321, actionVm.Action.FixedX);
                Assert.Equal(432, actionVm.Action.FixedY);

                var keyVm = vm.Macro.Actions[1];
                Assert.True(keyVm.IsKeyPress);
                keyVm.ApplyCapturedKey(HotkeyDefaults.VkLShift);
                Assert.Equal(HotkeyDefaults.VkLShift, keyVm.Action.Code);
                Assert.Equal(HotkeyDefaults.ScanLShift, keyVm.Action.ScanCode);
                Assert.Equal("Left Shift", keyVm.KeyFieldText);

                Assert.True(vm.Macro.AddTriggerCommand.CanExecute(null));
                vm.Macro.AddTriggerCommand.Execute(null);
                Assert.Single(vm.Macro.SelectedMacro!.Macro.AdditionalTriggers);
                Assert.Equal(2, vm.Macro.SelectedMacro.TriggerSlots.Count);

                vm.Macro.NewHoldKeyMacroCommand.Execute(null);
                var holdKey = Assert.Single(vm.ActiveProfile.Macros, m => m.Type == MacroType.HoldKey);
                Assert.Equal(MacroType.HoldKey, holdKey.Type);
                Assert.NotNull(holdKey.HoldKey);
                vm.Macro.BeginHoldKeyCapture();
                Assert.True(vm.Macro.IsCapturingHoldKey);
                vm.Macro.ApplyHoldKeyCapturedKey(0xA3); // Right Ctrl
                Assert.Equal(0xA3, holdKey.HoldKey!.Code);
                Assert.Equal(0x1D, holdKey.HoldKey.ScanCode);
                Assert.Equal("Right Ctrl", vm.Macro.HoldKeyKeyFieldText);
            }
            finally
            {
                vm.Dispose();
            }
        });
    }
}

/// <summary>Fake engine for UI view-model tests; records configured state and never generates input.</summary>
internal sealed class FakeAutomationEngine : IAutomationEngine
{
    public EngineStatus Status { get; private set; } = EngineStatus.Idle;

    public ClickerConfig? ConfiguredClicker { get; private set; }

    public IReadOnlyList<MacroDefinition> ConfiguredMacros { get; private set; } = Array.Empty<MacroDefinition>();

    public HotkeySettings? ConfiguredHotkeys { get; private set; }

    public event EventHandler<EngineStatus>? StatusChanged;
    public event EventHandler<PointCapturedEventArgs>? PointCaptured;
    public event EventHandler<RecordingCompletedEventArgs>? RecordingCompleted
    {
        add { }
        remove { }
    }

    public event EventHandler<RecordingProgressEventArgs>? RecordingProgress
    {
        add { }
        remove { }
    }

    public event EventHandler? ProfileSwitchRequested;

    public bool IsHotkeySuspended { get; set; }

    public void Configure(ClickerConfig clicker, IReadOnlyList<MacroDefinition> macros, HotkeySettings hotkeys)
    {
        ConfiguredClicker = clicker.Clone();
        ConfiguredMacros = macros;
        ConfiguredHotkeys = hotkeys.Clone();
    }

    public void SetActiveWorkspace(WorkspaceTool workspace, string? selectedMacroId)
    {
    }

    public bool ToggleClicker() => false;

    public bool StartClicker() => false;

    public void StopClicker()
    {
    }

    public void SetRecordingPreRoll(int seconds)
    {
    }

    public bool StartRecording() => false;

    public bool RemoveLastRecordedAction() => false;

    public void StopRecording()
    {
    }

    public bool ToggleMacro(string macroId) => false;

    public bool ToggleMacroPause() => false;

    public bool TogglePause() => false;

    public void StopMacro()
    {
    }

    public void StopAll()
    {
    }

    public CursorPoint GetCursorPosition() => new(10, 20);

    public void ClearError()
    {
    }

    public void Dispose()
    {
        StatusChanged = null;
        PointCaptured = null;
        ProfileSwitchRequested = null;
    }

    public void RaiseStatus(EngineStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    public void RaisePointCaptured(CursorPoint point) => PointCaptured?.Invoke(this, new PointCapturedEventArgs(point));

    public void RaiseProfileSwitch() => ProfileSwitchRequested?.Invoke(this, EventArgs.Empty);
}
