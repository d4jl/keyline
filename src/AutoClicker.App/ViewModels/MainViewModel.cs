using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using AutoClicker.App.Services;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;
using AutoClicker.Core.Services;
using Wpf.Ui.Controls;

namespace AutoClicker.App.ViewModels;

public enum GlobalHotkeyKind
{
    StartStopClicker,
    CapturePoint,
    Record,
    StopMacro,
    PauseResume,
    EmergencyStop,
    ProfileSwitch,
}

/// <summary>
/// Application controller and shell view model. Owns the store, engine, settings, profiles,
/// active profile, tabs, dialogs, and toasts. All engine events are marshalled to the UI thread.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly IAutomationEngine _engine;
    private readonly AppDataStore? _store;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly HashSet<string> _dirtyMacros = new(StringComparer.Ordinal);
    private EngineStatus _status = EngineStatus.Idle;
    private EngineStatus? _pendingStatus;
    private DateTime _lastStatusApplyUtc = DateTime.MinValue;
    private DateTime _lastToastPruneUtc = DateTime.MinValue;
    private AppProfile _activeProfile;
    private ClickerViewModel _clicker;
    private MacroViewModel _macro;
    private SettingsViewModel _preferences;
    private bool _persistenceEnabled;
    private bool _dirty;
    private bool _syncingProfiles;
    private bool _shutdown;
    private string? _startupProblem;
    private string? _lastErrorToast;
    private int _selectedTab;
    private bool _ready;
    private bool _bypassTabGuard;
    private bool _recordingCompletedPending;
    private MacroViewModel? _recordingOwner;

    // Recording / pre-roll chrome state for the Macro tab (updated ~10 Hz).
    private readonly DispatcherTimer _recChromeTimer;
    private DateTime _liveRecordingStartUtc;
    private double _liveRecordingProgressMs;
    private DateTime _preRollStartUtc;
    private double _preRollTotalMs;
    private string _lastRecElapsedText = string.Empty;
    private string _lastPreRollRemainingText = string.Empty;

    // Shortcut cheat-sheet overlay.
    private bool _isShortcutOverlayOpen;

    // Workbench telemetry: current run identity, OUTPUT log and run history.
    private string _runMode = string.Empty;
    private string _runTargetName = string.Empty;
    private DateTime _runStartedAt = DateTime.Now;
    private long? _runTargetClicks;
    private double? _runTargetDurationMs;
    private bool _runLoopMacro;
    private double _runMacroExpectedMs;
    private const int MaxLogLines = 60;

    // Dialog state
    private bool _isDialogOpen;
    private string _dialogTitle = string.Empty;
    private string _dialogMessage = string.Empty;
    private SymbolRegular _dialogSymbol;
    private string _dialogTone = "Default";
    private string _dialogPrimaryText = "OK";
    private string _dialogSecondaryText = "Cancel";
    private bool _showDialogCancel;
    private bool _dialogHasInput;
    private string _dialogInputText = string.Empty;
    private string? _dialogInputError;
    private string _dialogInputPlaceholder = string.Empty;
    private bool _dialogPrimaryIsDanger;
    private Action<string?>? _dialogPrimaryAction;
    private Action? _dialogSecondaryAction;
    private Func<string, string?>? _dialogValidate;

    public MainViewModel(
        IAutomationEngine engine,
        AppDataStore? store,
        AppSettings settings,
        IReadOnlyList<AppProfile> profiles,
        bool persistenceEnabled,
        string? startupProblem)
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _engine = engine;
        _store = store;
        _settings = settings;
        _persistenceEnabled = persistenceEnabled && store is not null;
        _startupProblem = startupProblem;

        Layout = new LayoutViewModel();

        var profileList = profiles.Count > 0 ? profiles.ToList() : new List<AppProfile>();
        if (profileList.Count == 0)
        {
            profileList.Add(CreateFallbackProfile());
        }

        _activeProfile = profileList.FirstOrDefault(p => p.Id == settings.ActiveProfileId) ?? profileList[0];
        _settings.ActiveProfileId = _activeProfile.Id;

        _syncingProfiles = true;
        Profiles = new ObservableCollection<AppProfile>(profileList);
        _syncingProfiles = false;

        _selectedTab = ParseTab(_settings.LastSelectedTab);

        // Run history comes from settings (newest first, capped at HistoryLimits.MaxEntries).
        _settings.RecentRuns ??= new List<RunHistoryEntry>();
        while (_settings.RecentRuns.Count > HistoryLimits.MaxEntries)
        {
            _settings.RecentRuns.RemoveAt(_settings.RecentRuns.Count - 1);
        }

        foreach (var entry in _settings.RecentRuns)
        {
            RecentRuns.Add(new RunHistoryEntryViewModel(entry));
        }

        CommandPalette = new CommandPaletteViewModel();

        _clicker = new ClickerViewModel(this, _activeProfile);
        _macro = new MacroViewModel(this, _activeProfile);
        _preferences = new SettingsViewModel(this, _activeProfile);

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _saveTimer.Tick += (_, _) => FlushSave();

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            if (_pendingStatus is not null)
            {
                ApplyStatus(_pendingStatus);
            }
        };

        _toastTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _toastTimer.Tick += (_, _) => PruneToasts();

        _recChromeTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _recChromeTimer.Tick += (_, _) => UpdateRecChromeLiveTexts();

        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.PointCaptured += OnEnginePointCaptured;
        _engine.RecordingCompleted += OnEngineRecordingCompleted;
        _engine.RecordingProgress += OnEngineRecordingProgress;
        _engine.ProfileSwitchRequested += OnEngineProfileSwitchRequested;

        SelectTabCommand = new RelayCommand(p => SelectTabFromParameter(p));
        StopAllCommand = new RelayCommand(ExecuteStopAll, () => IsActive || IsError);
        NewProfileCommand = new RelayCommand(NewProfile);
        DuplicateProfileCommand = new RelayCommand(DuplicateActiveProfile);
        RenameProfileCommand = new RelayCommand(RenameActiveProfile, () => CanRenameProfile);
        DeleteProfileCommand = new RelayCommand(DeleteActiveProfile, () => CanDeleteProfile);
        ExportProfileCommand = new RelayCommand(ExportActiveProfile);
        ImportProfileCommand = new RelayCommand(ImportProfileBundle);
        ClearLogCommand = new RelayCommand(ClearLog);
        ClearHistoryCommand = new RelayCommand(ClearHistory, () => HasHistory);
        HideHudCommand = new RelayCommand(() => SetShowMiniHud(false));
        ShowMainWindowCommand = new RelayCommand(() => RequestShowMainWindow?.Invoke());
        OpenCommandPaletteCommand = new RelayCommand(OpenCommandPalette);
        ToggleMiniHudCommand = new RelayCommand(() => SetShowMiniHud(!_settings.ShowMiniHud));
        CloseShortcutOverlayCommand = new RelayCommand(CloseShortcutOverlay);
        DialogPrimaryCommand = new RelayCommand(ExecuteDialogPrimary);
        DialogSecondaryCommand = new RelayCommand(ExecuteDialogSecondary);
        DismissToastCommand = new RelayCommand(p =>
        {
            if (p is ToastViewModel toast)
            {
                Toasts.Remove(toast);
            }
        });

        // Read the initial engine snapshot defensively.
        try
        {
            _status = _engine.Status ?? EngineStatus.Idle;
        }
        catch
        {
            _status = EngineStatus.Idle;
        }

        _lastStatusApplyUtc = DateTime.UtcNow;
        _ready = true;
        ConfigureEngine();
        NotifyStatusChanged();
        Clicker.OnStatusChanged(_status);
        Macro.OnStatusChanged(_status);
        RaiseTrayState();

        AppendLog("ready", BuildProfileReadyLog());
    }

    public IAutomationEngine Engine => _engine;

    public AppDataStore? Store => _store;

    public AppSettings Settings => _settings;

    public LayoutViewModel Layout { get; }

    public ObservableCollection<AppProfile> Profiles { get; }

    public ObservableCollection<ToastViewModel> Toasts { get; } = new();

    /// <summary>OUTPUT log lines (newest last, capped at 60).</summary>
    public ObservableCollection<LogEntryViewModel> LogEntries { get; } = new();

    /// <summary>Finished clicker / macro / hold runs, newest first (persisted in settings).</summary>
    public ObservableCollection<RunHistoryEntryViewModel> RecentRuns { get; } = new();

    public CommandPaletteViewModel CommandPalette { get; }

    public bool HasHistory => RecentRuns.Count > 0;

    public bool HistoryEmpty => RecentRuns.Count == 0;

    /// <summary>Invoked by the HUD "open" button to restore the main window (set by App).</summary>
    public Action? RequestShowMainWindow { get; set; }

    /// <summary>Raised when settings.ShowMiniHud changes so App can show/hide the HUD window.</summary>
    public event EventHandler? MiniHudVisibilityChanged;

    public AppProfile ActiveProfile => _activeProfile;

    public ClickerViewModel Clicker
    {
        get => _clicker;
        private set => Set(ref _clicker, value);
    }

    public MacroViewModel Macro
    {
        get => _macro;
        private set => Set(ref _macro, value);
    }

    public SettingsViewModel Preferences
    {
        get => _preferences;
        private set => Set(ref _preferences, value);
    }

    public bool PersistenceEnabled => _persistenceEnabled;

    public bool CanRenameProfile => !_activeProfile.IsBuiltIn;

    public bool CanDeleteProfile => !_activeProfile.IsBuiltIn && Profiles.Count > 1;

    /// <summary>Two-way binding source for the profile picker in the title bar.</summary>
    public AppProfile? SelectedProfile
    {
        get => _activeProfile;
        set
        {
            if (value is null || _syncingProfiles)
            {
                return;
            }

            if (!ReferenceEquals(value, _activeProfile))
            {
                SwitchProfile(value);
            }

            OnPropertyChanged();
        }
    }

    // ------------------------------------------------------------------
    // Tabs
    // ------------------------------------------------------------------

    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            var clamped = Math.Clamp(value, 0, 2);
            if (clamped == _selectedTab)
            {
                return;
            }

            if (!_bypassTabGuard)
            {
                // Pre-roll owns the workspace too until recording starts or is cancelled.
                if (_status.Activity == EngineActivity.CountdownRecording)
                {
                    ShowToast("Cancel the pre-roll before switching tabs.", ToastKind.Warning);
                    OnPropertyChanged(nameof(SelectedTab));
                    OnPropertyChanged(nameof(IsClickerTab));
                    OnPropertyChanged(nameof(IsMacroTab));
                    OnPropertyChanged(nameof(IsSettingsTab));
                    return;
                }

                // Recording owns the workspace: F7 auto-switches to Macro, everything else must wait for Stop.
                if (_status.Activity == EngineActivity.Recording || Macro.HasRecordingDraft)
                {
                    ShowToast("Stop recording before switching tabs.", ToastKind.Warning);
                    OnPropertyChanged(nameof(SelectedTab));
                    OnPropertyChanged(nameof(IsClickerTab));
                    OnPropertyChanged(nameof(IsMacroTab));
                    OnPropertyChanged(nameof(IsSettingsTab));
                    return;
                }

                // Only one tool may run at a time: switching tabs stops a running clicker / macro / hold first.
                if (_status.Activity is EngineActivity.CountdownClicker or EngineActivity.RunningClicker
                    or EngineActivity.RunningMacro or EngineActivity.HoldToRepeat)
                {
                    StopAutomationForTabSwitch(clamped);
                }
            }

            if (!Set(ref _selectedTab, clamped))
            {
                return;
            }

            _settings.LastSelectedTab = clamped switch { 0 => "clicker", 1 => "macro", _ => "settings" };
            SaveSettingsNow();
            OnPropertyChanged(nameof(IsClickerTab));
            OnPropertyChanged(nameof(IsMacroTab));
            OnPropertyChanged(nameof(IsSettingsTab));
            OnPropertyChanged(nameof(TriggerHint));
            OnPropertyChanged(nameof(ArmedToolText));

            // Macro triggers are global; the primary action hotkey follows the active tab.
            ApplyActiveWorkspace();
        }
    }

    private void StopAutomationForTabSwitch(int newTab)
    {
        var mode = _status.Activity switch
        {
            EngineActivity.CountdownClicker or EngineActivity.RunningClicker => "clicking",
            EngineActivity.RunningMacro => "macro playback",
            EngineActivity.HoldToRepeat => "hold-to-repeat",
            _ => "automation",
        };

        try
        {
            _engine.StopAll();
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't stop " + mode + ": " + ex.Message, ToastKind.Error);
        }

        var tabName = TabDisplayName(newTab);
        AppendLog("stop", $"stopped {mode} · switched to {tabName}");
        ShowToast($"Stopped {mode} — switched to {tabName}.", ToastKind.Info);
    }

    private static string TabDisplayName(int tab) => tab switch
    {
        0 => "Auto Clicker",
        1 => "Macro",
        _ => "Settings",
    };

    public bool IsClickerTab
    {
        get => SelectedTab == 0;
        set { if (value) SelectedTab = 0; }
    }

    public bool IsMacroTab
    {
        get => SelectedTab == 1;
        set { if (value) SelectedTab = 1; }
    }

    public bool IsSettingsTab
    {
        get => SelectedTab == 2;
        set { if (value) SelectedTab = 2; }
    }

    public RelayCommand SelectTabCommand { get; }

    // ------------------------------------------------------------------
    // Shortcut cheat-sheet overlay
    // ------------------------------------------------------------------

    public bool IsShortcutOverlayOpen
    {
        get => _isShortcutOverlayOpen;
        private set => Set(ref _isShortcutOverlayOpen, value);
    }

    public void OpenShortcutOverlay()
    {
        if (IsDialogOpen)
        {
            return;
        }

        CommandPalette.Close();
        IsShortcutOverlayOpen = true;
    }

    public void CloseShortcutOverlay() => IsShortcutOverlayOpen = false;

    // ------------------------------------------------------------------
    // Commands
    // ------------------------------------------------------------------

    public RelayCommand StopAllCommand { get; }

    public RelayCommand NewProfileCommand { get; }

    public RelayCommand DuplicateProfileCommand { get; }

    public RelayCommand RenameProfileCommand { get; }

    public RelayCommand DeleteProfileCommand { get; }

    public RelayCommand ExportProfileCommand { get; }

    public RelayCommand ImportProfileCommand { get; }

    public RelayCommand ClearLogCommand { get; }

    public RelayCommand ClearHistoryCommand { get; }

    public RelayCommand HideHudCommand { get; }

    public RelayCommand ShowMainWindowCommand { get; }

    public RelayCommand OpenCommandPaletteCommand { get; }

    public RelayCommand ToggleMiniHudCommand { get; }

    public RelayCommand CloseShortcutOverlayCommand { get; }

    public RelayCommand DialogPrimaryCommand { get; }

    public RelayCommand DialogSecondaryCommand { get; }

    public RelayCommand DismissToastCommand { get; }

    // ------------------------------------------------------------------
    // Engine status (read-only projections)
    // ------------------------------------------------------------------

    public EngineStatus Status => _status;

    public bool IsActive => _status.IsActive;

    public bool IsError => _status.IsError;

    /// <summary>True while the engine is recording/pre-rolling or the live recording draft exists in memory.</summary>
    public bool IsRecordingInProgress =>
        (_status.Activity is EngineActivity.Recording or EngineActivity.CountdownRecording) || Macro.HasRecordingDraft;

    public bool IsRecording => _status.Activity == EngineActivity.Recording;

    public bool IsRecordingPreRoll => _status.Activity == EngineActivity.CountdownRecording;

    /// <summary>Idle "Macro" label visibility on the tab (hidden while REC / PRE-ROLL chrome is shown).</summary>
    public bool ShowMacroTabLabel => !IsRecording && !IsRecordingPreRoll;

    public string RecElapsedText => FormatChromeElapsed(GetLiveRecordingElapsedMs());

    /// <summary>Tab-strip recording chrome text, e.g. "REC 00:05".</summary>
    public string RecChromeText => $"REC {RecElapsedText}";

    public string PreRollRemainingText => FormatPreRollRemaining(GetPreRollRemainingMs());

    /// <summary>Tab-strip pre-roll chrome text, e.g. "PRE-ROLL 2.4s".</summary>
    public string PreRollChromeText => $"PRE-ROLL {PreRollRemainingText}";

    public bool IsPaused => _status.IsPaused && (_status.Activity is EngineActivity.RunningMacro or EngineActivity.RunningClicker);

    public bool ClickerActive => _status.Activity is EngineActivity.RunningClicker or EngineActivity.CountdownClicker;

    public bool ClickerPaused => _status.Activity == EngineActivity.RunningClicker && _status.IsPaused;

    public bool CanStopAll => IsActive || IsError;

    public bool ShowClickerTabDot => _status.Activity is EngineActivity.RunningClicker or EngineActivity.CountdownClicker
        or EngineActivity.Recording or EngineActivity.CountdownRecording;

    public bool ShowMacroTabDot => _status.Activity is EngineActivity.RunningMacro or EngineActivity.HoldToRepeat or EngineActivity.HoldKey
        or EngineActivity.Recording or EngineActivity.CountdownRecording;

    public string StatusPillKind => _status.Activity switch
    {
        EngineActivity.Idle => "Idle",
        EngineActivity.CountdownClicker or EngineActivity.CountdownRecording => "Countdown",
        EngineActivity.RunningMacro or EngineActivity.RunningClicker when _status.IsPaused => "Paused",
        EngineActivity.RunningClicker or EngineActivity.RunningMacro or EngineActivity.HoldToRepeat or EngineActivity.HoldKey => "Running",
        EngineActivity.Recording => "Recording",
        EngineActivity.Error => "Error",
        _ => "Idle",
    };

    public string StatusPillText => _status.Activity switch
    {
        EngineActivity.Idle => "Idle",
        EngineActivity.CountdownClicker => "Starting…",
        EngineActivity.CountdownRecording => "Pre-roll",
        EngineActivity.RunningClicker => _status.IsPaused ? "Paused" : "Clicking",
        EngineActivity.RunningMacro => _status.IsPaused
            ? (string.IsNullOrWhiteSpace(_status.Detail) ? "Paused" : $"Paused · {_status.Detail}")
            : (string.IsNullOrWhiteSpace(_status.Detail) ? "Playing macro" : $"Playing · {_status.Detail}"),
        EngineActivity.HoldToRepeat => string.IsNullOrWhiteSpace(_status.Detail) ? "Holding" : $"Holding · {_status.Detail}",
        EngineActivity.HoldKey => string.IsNullOrWhiteSpace(_status.Detail) ? "Holding key" : $"Holding key · {_status.Detail}",
        EngineActivity.Recording => "Recording",
        EngineActivity.Error => "Error",
        _ => "Idle",
    };

    /// <summary>Short state label for the mini HUD (Clicking / Holding / Macro / Paused / Pre-roll / Recording / Idle / Error).</summary>
    public string HudStateText => _status.Activity switch
    {
        EngineActivity.Idle => "Idle",
        EngineActivity.CountdownClicker => "Starting…",
        EngineActivity.CountdownRecording => "Pre-roll",
        EngineActivity.RunningClicker => _status.IsPaused ? "Paused" : "Clicking",
        EngineActivity.RunningMacro => _status.IsPaused ? "Paused" : "Macro",
        EngineActivity.HoldToRepeat => "Holding",
        EngineActivity.HoldKey => "Holding",
        EngineActivity.Recording => "Recording",
        EngineActivity.Error => "Error",
        _ => "Idle",
    };

    public bool HudShowsClicks => _status.Activity is EngineActivity.Idle or EngineActivity.CountdownClicker
        or EngineActivity.RunningClicker or EngineActivity.Error;

    public string HudCaptionText => HudShowsClicks ? "CLICKS" : "ELAPSED";

    public string HudProfileName => _activeProfile.Name;

    public string ActiveModeText => _status.Activity switch
    {
        EngineActivity.Idle => "Idle",
        EngineActivity.CountdownClicker => "Auto Clicker · countdown",
        EngineActivity.RunningClicker => _status.IsPaused ? "Auto Clicker · paused" : "Auto Clicker · running",
        EngineActivity.CountdownRecording => "Recording · pre-roll",
        EngineActivity.Recording => "Recording",
        EngineActivity.RunningMacro => _status.IsPaused ? "Macro · paused" : "Macro · playing",
        EngineActivity.HoldToRepeat => "Hold-to-repeat",
        EngineActivity.HoldKey => "Hold key",
        EngineActivity.Error => "Error",
        _ => "Idle",
    };

    public string TriggerHint
    {
        get
        {
            var p = _activeProfile;
            var clickerKey = FormatOrNull(p.StartStopClickerHotkey);
            var captureKey = FormatOrNull(p.CapturePointHotkey);
            var recordKey = FormatOrNull(p.RecordHotkey);
            var stopKey = FormatOrNull(p.StopMacroHotkey);

            return _status.Activity switch
            {
                EngineActivity.RunningClicker or EngineActivity.CountdownClicker =>
                    clickerKey is null ? "No clicker hotkey" : $"{clickerKey} start/stop",
                EngineActivity.CountdownRecording =>
                    recordKey is null ? "Cancel pre-roll on Macro tab" : $"{recordKey} cancel pre-roll",
                EngineActivity.Recording =>
                    recordKey is null ? "Stop recording on Macro tab" : $"{recordKey} finish recording",
                EngineActivity.RunningMacro =>
                    stopKey is null ? "Stop All stops playback" : $"{stopKey} stop macro",
                EngineActivity.HoldToRepeat or EngineActivity.HoldKey => "Release trigger to stop",
                EngineActivity.Error => "Stop All clears error",
                _ => BuildIdleTriggerHint(clickerKey, captureKey, recordKey, stopKey),
            };
        }
    }

    private string BuildIdleTriggerHint(string? clickerKey, string? captureKey, string? recordKey, string? stopKey) => _selectedTab switch
    {
        1 => BuildMacroHotkeyHint(clickerKey, recordKey, stopKey),
        2 => recordKey is null
            ? "Macro triggers active"
            : $"{recordKey} record · macro triggers active",
        _ => BuildIdleHotkeyHint(clickerKey, captureKey, recordKey),
    };

    private static string BuildMacroHotkeyHint(string? primaryKey, string? recordKey, string? stopKey)
    {
        var parts = new List<string>(3);
        if (primaryKey is not null) parts.Add($"{primaryKey} play/stop");
        if (recordKey is not null) parts.Add($"{recordKey} record");
        if (stopKey is not null) parts.Add($"{stopKey} stop macro");
        return parts.Count > 0 ? string.Join(" · ", parts) : "No global hotkeys";
    }

    public string ContextInfo => $"{_activeProfile.Name} · {ContextSaveState}";

    public string ContextProfileName => _activeProfile.Name;

    public string ContextSaveState => !_persistenceEnabled ? "Not saving" : _dirty ? "Saving…" : "Saved";

    public string ThemeName => ThemeCatalog.GetName(_settings.Theme);

    public bool IsHudEnabled => _settings.ShowMiniHud;

    public bool HudShowCounter => _settings.ShowHudCounter;

    public bool HudShowTimer => _settings.ShowHudTimer;

    public bool HudShowGraph => _settings.ShowHudGraph;

    public bool HudShowBadge => _settings.ShowHudBadge;

    /// <summary>Elapsed timer text for the mini HUD (active run elapsed time).</summary>
    public string HudTimerText
    {
        get
        {
            var elapsed = Math.Max(0, _status.ElapsedMs);
            var span = TimeSpan.FromMilliseconds(elapsed);
            return span.TotalHours >= 1
                ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
                : $"{span.Minutes:00}:{span.Seconds:00}.{span.Milliseconds / 100}";
        }
    }

    public void NotifyHudOptionsChanged()
    {
        OnPropertyChanged(nameof(HudShowCounter));
        OnPropertyChanged(nameof(HudShowTimer));
        OnPropertyChanged(nameof(HudShowGraph));
        OnPropertyChanged(nameof(HudShowBadge));
        OnPropertyChanged(nameof(HudTimerText));
    }

    /// <summary>Concise uppercase badge for the mini HUD describing the armed/running tool.</summary>
    public string ArmedToolText
    {
        get
        {
            switch (_status.Activity)
            {
                case EngineActivity.Recording:
                    return "RECORDING";
                case EngineActivity.CountdownRecording:
                    return "PRE-ROLL";
                case EngineActivity.RunningClicker:
                    return _status.IsPaused ? "PAUSED" : "CLICKER RUNNING";
                case EngineActivity.CountdownClicker:
                    return "CLICKER STARTING";
                case EngineActivity.RunningMacro:
                    return _status.IsPaused ? "PAUSED" : "MACRO PLAYING";
                case EngineActivity.HoldToRepeat:
                    return "MACRO HOLDING";
                case EngineActivity.HoldKey:
                    return "MACRO HOLDING";
                case EngineActivity.Error:
                    return "ERROR";
            }

            return _selectedTab switch
            {
                0 => "AUTO CLICKER ARMED",
                1 => FormatArmedMacro(_macro?.SelectedMacro?.Macro.Name),
                _ => "SETTINGS",
            };
        }
    }

    private static string FormatArmedMacro(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "MACRO · NONE";
        }

        var upper = name!.Trim().ToUpperInvariant();
        const int maxNameLength = 16;
        if (upper.Length > maxNameLength)
        {
            upper = upper[..maxNameLength].TrimEnd() + "…";
        }

        return $"MACRO · {upper}";
    }

    // Keycap labels for the shortcut cheat-sheet (reflect the active profile's bindings).
    public string PrimaryHotkeyText => FormatOrNull(_activeProfile.StartStopClickerHotkey) ?? "Not set";

    public string CaptureHotkeyText => FormatOrNull(_activeProfile.CapturePointHotkey) ?? "Not set";

    public string RecordHotkeyText => FormatOrNull(_activeProfile.RecordHotkey) ?? "Not set";

    public string StopMacroHotkeyText => FormatOrNull(_activeProfile.StopMacroHotkey) ?? "Not set";

    public string PauseResumeHotkeyText => FormatOrNull(_activeProfile.PauseResumeHotkey) ?? "Not set";

    public string ProfileSwitchHotkeyText => FormatOrNull(_settings.ProfileSwitchHotkey) ?? "Not set";

    public string EmergencyHotkeyText => FormatOrNull(_activeProfile.EmergencyStopHotkey) ?? "Not set";

    public string ContextHudOrMacro => _settings.ShowMiniHud
        ? "HUD on"
        : _activeProfile.Macros.Count == 1 ? "1 macro" : $"{_activeProfile.Macros.Count} macros";

    public string TrayTooltip
    {
        get
        {
            var detail = _status.Activity switch
            {
                EngineActivity.RunningClicker => _status.IsPaused ? "Clicking paused" : $"Clicking · {_status.ClickCount:N0} clicks",
                EngineActivity.CountdownClicker => "Clicker countdown",
                EngineActivity.CountdownRecording => "Pre-roll — recording starting",
                EngineActivity.Recording => "Recording macro",
                EngineActivity.RunningMacro => _status.IsPaused ? "Macro paused" : string.IsNullOrWhiteSpace(_status.Detail) ? "Playing macro" : $"Playing {_status.Detail}",
                EngineActivity.HoldToRepeat => "Hold-to-repeat active",
                EngineActivity.HoldKey => "Hold-key active",
                EngineActivity.Error => "Error — open the app",
                _ => "Idle",
            };
            return $"Keyline — {detail}";
        }
    }

    public event EventHandler? TrayStateChanged;

    // ------------------------------------------------------------------
    // Dialog state
    // ------------------------------------------------------------------

    public bool IsDialogOpen
    {
        get => _isDialogOpen;
        private set => Set(ref _isDialogOpen, value);
    }

    public string DialogTitle
    {
        get => _dialogTitle;
        private set => Set(ref _dialogTitle, value);
    }

    public string DialogMessage
    {
        get => _dialogMessage;
        private set => Set(ref _dialogMessage, value);
    }

    public SymbolRegular DialogSymbol
    {
        get => _dialogSymbol;
        private set => Set(ref _dialogSymbol, value);
    }

    public string DialogTone
    {
        get => _dialogTone;
        private set => Set(ref _dialogTone, value);
    }

    public string DialogPrimaryText
    {
        get => _dialogPrimaryText;
        private set => Set(ref _dialogPrimaryText, value);
    }

    public string DialogSecondaryText
    {
        get => _dialogSecondaryText;
        private set => Set(ref _dialogSecondaryText, value);
    }

    public bool ShowDialogCancel
    {
        get => _showDialogCancel;
        private set => Set(ref _showDialogCancel, value);
    }

    public bool DialogHasInput
    {
        get => _dialogHasInput;
        private set => Set(ref _dialogHasInput, value);
    }

    public string DialogInputText
    {
        get => _dialogInputText;
        set
        {
            if (Set(ref _dialogInputText, value))
            {
                DialogInputError = null;
            }
        }
    }

    public string? DialogInputError
    {
        get => _dialogInputError;
        private set => Set(ref _dialogInputError, value);
    }

    public string DialogInputPlaceholder
    {
        get => _dialogInputPlaceholder;
        private set => Set(ref _dialogInputPlaceholder, value);
    }

    public bool DialogPrimaryIsDanger
    {
        get => _dialogPrimaryIsDanger;
        private set => Set(ref _dialogPrimaryIsDanger, value);
    }

    // ------------------------------------------------------------------
    // Layout / startup
    // ------------------------------------------------------------------

    public void UpdateLayout(double width) => Layout.Update(width);

    /// <summary>
    /// Shows the startup recovery notice when saved data couldn't be loaded. When there is no startup
    /// problem this does nothing, so the app opens straight to the main UI with no launch-blocking modal.
    /// </summary>
    public void MaybeShowStartupDialogs()
    {
        if (string.IsNullOrEmpty(_startupProblem))
        {
            return;
        }

        var problem = _startupProblem!;
        _startupProblem = null;
        ShowNotice(
            "Saved data couldn't be loaded",
            problem + "\n\nKeyline will run without saving so existing files stay untouched.",
            SymbolRegular.Warning20,
            DialogToneKind.Warning,
            "Continue",
            null);
    }

    public void ShowNotice(string title, string message, SymbolRegular symbol, DialogToneKind tone, string primaryText, Action? onPrimary)
    {
        _dialogValidate = null;
        _dialogPrimaryAction = _ =>
        {
            CloseDialog();
            onPrimary?.Invoke();
        };
        _dialogSecondaryAction = null;
        DialogTitle = title;
        DialogMessage = message;
        DialogSymbol = symbol;
        DialogTone = tone.ToString();
        DialogPrimaryText = primaryText;
        DialogSecondaryText = "Cancel";
        ShowDialogCancel = false;
        DialogHasInput = false;
        DialogInputText = string.Empty;
        DialogInputError = null;
        DialogPrimaryIsDanger = false;
        IsDialogOpen = true;
    }

    public void Confirm(string title, string message, string primaryText, bool danger, Action onConfirm)
    {
        _dialogValidate = null;
        _dialogPrimaryAction = _ =>
        {
            CloseDialog();
            onConfirm();
        };
        _dialogSecondaryAction = CloseDialog;
        DialogTitle = title;
        DialogMessage = message;
        DialogSymbol = danger ? SymbolRegular.Delete20 : SymbolRegular.Question20;
        DialogTone = danger ? DialogToneKind.Danger.ToString() : DialogToneKind.Default.ToString();
        DialogPrimaryText = primaryText;
        DialogSecondaryText = "Cancel";
        ShowDialogCancel = true;
        DialogHasInput = false;
        DialogInputText = string.Empty;
        DialogInputError = null;
        DialogPrimaryIsDanger = danger;
        IsDialogOpen = true;
    }

    public void PromptText(
        string title,
        string message,
        string initialText,
        string placeholder,
        string primaryText,
        Func<string, string?> validate,
        Action<string> onAccept)
    {
        _dialogValidate = validate;
        _dialogPrimaryAction = text =>
        {
            CloseDialog();
            onAccept(text ?? string.Empty);
        };
        _dialogSecondaryAction = CloseDialog;
        DialogTitle = title;
        DialogMessage = message;
        DialogSymbol = SymbolRegular.Edit20;
        DialogTone = DialogToneKind.Default.ToString();
        DialogPrimaryText = primaryText;
        DialogSecondaryText = "Cancel";
        ShowDialogCancel = true;
        DialogHasInput = true;
        DialogInputPlaceholder = placeholder;
        DialogInputText = initialText;
        DialogInputError = null;
        DialogPrimaryIsDanger = false;
        IsDialogOpen = true;
    }

    private void ExecuteDialogPrimary()
    {
        var primary = _dialogPrimaryAction;
        if (DialogHasInput)
        {
            var text = DialogInputText ?? string.Empty;
            if (_dialogValidate is not null)
            {
                var error = _dialogValidate(text);
                if (error is not null)
                {
                    DialogInputError = error;
                    return;
                }
            }

            primary?.Invoke(text);
            return;
        }

        primary?.Invoke(null);
    }

    private void ExecuteDialogSecondary()
    {
        var secondary = _dialogSecondaryAction;
        CloseDialog();
        secondary?.Invoke();
    }

    private void CloseDialog()
    {
        IsDialogOpen = false;
        _dialogPrimaryAction = null;
        _dialogSecondaryAction = null;
        _dialogValidate = null;
    }

    // ------------------------------------------------------------------
    // Toasts
    // ------------------------------------------------------------------

    public void ShowToast(string message, ToastKind kind = ToastKind.Info)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => ShowToast(message, kind)));
            return;
        }

        while (Toasts.Count >= 4)
        {
            Toasts.RemoveAt(0);
        }

        Toasts.Add(new ToastViewModel(message, kind));
        if (!_toastTimer.IsEnabled)
        {
            _toastTimer.Start();
        }
    }

    private void PruneToasts()
    {
        var now = DateTime.UtcNow;
        var maxAge = UiTiming.ToastDuration + TimeSpan.FromMilliseconds(400);
        for (var i = Toasts.Count - 1; i >= 0; i--)
        {
            if (now - Toasts[i].CreatedUtc > maxAge)
            {
                Toasts.RemoveAt(i);
            }
        }

        if (Toasts.Count == 0)
        {
            _toastTimer.Stop();
        }
    }

    // ------------------------------------------------------------------
    // Tab selection
    // ------------------------------------------------------------------

    private void SelectTabFromParameter(object? parameter)
    {
        switch (parameter)
        {
            case int i:
                SelectedTab = i;
                break;
            case string s when int.TryParse(s, out var parsed):
                SelectedTab = parsed;
                break;
            case string s when s.Equals("clicker", StringComparison.OrdinalIgnoreCase):
                SelectedTab = 0;
                break;
            case string s when s.Equals("macro", StringComparison.OrdinalIgnoreCase):
                SelectedTab = 1;
                break;
            case string s when s.Equals("settings", StringComparison.OrdinalIgnoreCase):
                SelectedTab = 2;
                break;
        }
    }

    private static int ParseTab(string? value) => value?.ToLowerInvariant() switch
    {
        "macro" => 1,
        "settings" => 2,
        _ => 0,
    };

    // ------------------------------------------------------------------
    // Engine wiring
    // ------------------------------------------------------------------

    public void ConfigureEngine()
    {
        try
        {
            var hotkeys = _activeProfile.ToHotkeySettings();
            hotkeys.ProfileSwitch = _settings.ProfileSwitchHotkey;
            _engine.Configure(_activeProfile.Clicker, _activeProfile.Macros, hotkeys);
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't apply settings to the automation engine: " + ex.Message, ToastKind.Error);
        }

        try
        {
            var preRoll = Math.Clamp(
                _settings.RecordingPreRollSeconds,
                RecordingLimits.MinPreRollSeconds,
                RecordingLimits.MaxPreRollSeconds);
            _engine.SetRecordingPreRoll(preRoll);
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't apply the recording pre-roll: " + ex.Message, ToastKind.Error);
        }

        // A Configure copy replaces the macro list; re-arm the active workspace right after it.
        ApplyActiveWorkspace();
        OnPropertyChanged(nameof(ArmedToolText));
    }

    /// <summary>
    /// Tells the engine which workspace owns the tab-scoped primary action and Capture Point hotkeys.
    /// Auto Clicker tab = clicker + capture; Macro tab = selected macro; Settings tab = none.
    /// Per-macro trigger hotkeys are global and remain active on every tab.
    /// </summary>
    private void ApplyActiveWorkspace()
    {
        if (!_ready)
        {
            return;
        }

        try
        {
            var workspace = _selectedTab switch
            {
                0 => WorkspaceTool.AutoClicker,
                1 => WorkspaceTool.Macro,
                _ => WorkspaceTool.None,
            };
            var selectedMacroId = workspace == WorkspaceTool.Macro ? _macro?.SelectedMacro?.Macro.Id : null;
            _engine.SetActiveWorkspace(workspace, selectedMacroId);
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't update the active workspace: " + ex.Message, ToastKind.Error);
        }
    }

    private void OnEngineProfileSwitchRequested(object? sender, EventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(CycleProfileFromHotkey));
            return;
        }

        CycleProfileFromHotkey();
    }

    private void CycleProfileFromHotkey()
    {
        if (Profiles.Count < 2)
        {
            return;
        }

        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before switching profiles.", ToastKind.Warning);
            return;
        }

        var previous = _activeProfile;
        var index = Profiles.IndexOf(previous);
        var next = Profiles[(index + 1) % Profiles.Count];
        SwitchProfile(next);
        if (!ReferenceEquals(previous, _activeProfile))
        {
            ShowToast($"Switched to profile '{_activeProfile.Name}'.", ToastKind.Info);
        }
    }

    /// <summary>Called by the Macro view model when its selection changes or a recording draft is created/finalised.</summary>
    public void OnMacroSelectionChanged()
    {
        ApplyActiveWorkspace();
        OnPropertyChanged(nameof(ArmedToolText));
    }

    // ------------------------------------------------------------------
    // Recording / pre-roll chrome (Macro tab REC mm:ss / PRE-ROLL x.xs)
    // ------------------------------------------------------------------

    private double GetLiveRecordingElapsedMs()
    {
        if (!IsRecording)
        {
            return 0;
        }

        var wall = Math.Max(0, (DateTime.UtcNow - _liveRecordingStartUtc).TotalMilliseconds);
        return Math.Max(_liveRecordingProgressMs, wall);
    }

    private double GetPreRollRemainingMs()
    {
        if (!IsRecordingPreRoll || _preRollTotalMs <= 0)
        {
            return 0;
        }

        var elapsed = Math.Max(0, (DateTime.UtcNow - _preRollStartUtc).TotalMilliseconds);
        return Math.Max(0, _preRollTotalMs - elapsed);
    }

    private static string FormatChromeElapsed(double ms)
    {
        var totalSeconds = (int)Math.Max(0, Math.Floor(ms / 1000.0));
        return (totalSeconds / 60).ToString("00", CultureInfo.InvariantCulture)
            + ":"
            + (totalSeconds % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    private static string FormatPreRollRemaining(double ms) =>
        (Math.Max(0, ms) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s";

    private void UpdateRecChromeLiveTexts()
    {
        if (IsRecording)
        {
            var text = FormatChromeElapsed(GetLiveRecordingElapsedMs());
            if (!string.Equals(text, _lastRecElapsedText, StringComparison.Ordinal))
            {
                _lastRecElapsedText = text;
                OnPropertyChanged(nameof(RecElapsedText));
                OnPropertyChanged(nameof(RecChromeText));
            }
        }

        if (IsRecordingPreRoll)
        {
            var remaining = FormatPreRollRemaining(GetPreRollRemainingMs());
            if (!string.Equals(remaining, _lastPreRollRemainingText, StringComparison.Ordinal))
            {
                _lastPreRollRemainingText = remaining;
                OnPropertyChanged(nameof(PreRollRemainingText));
                OnPropertyChanged(nameof(PreRollChromeText));
            }
        }
    }

    private void UpdateChromeState(EngineStatus previous, EngineStatus status)
    {
        var activity = status.Activity;

        if (activity == EngineActivity.Recording)
        {
            if (previous.Activity != EngineActivity.Recording)
            {
                _liveRecordingStartUtc = DateTime.UtcNow;
                _liveRecordingProgressMs = Math.Max(_liveRecordingProgressMs, Math.Max(0, status.ElapsedMs));
                _lastRecElapsedText = string.Empty;
            }
            else
            {
                _liveRecordingProgressMs = Math.Max(_liveRecordingProgressMs, Math.Max(0, status.ElapsedMs));
            }
        }

        if (activity == EngineActivity.CountdownRecording)
        {
            if (previous.Activity != EngineActivity.CountdownRecording)
            {
                _preRollTotalMs = Math.Max(1, status.TargetDurationMs ?? Math.Max(1, _settings.RecordingPreRollSeconds * 1000.0));
                _preRollStartUtc = DateTime.UtcNow.AddMilliseconds(-Math.Max(0, status.ElapsedMs));
                _lastPreRollRemainingText = string.Empty;
            }
            else
            {
                if (status.TargetDurationMs is > 0)
                {
                    _preRollTotalMs = Math.Max(1, status.TargetDurationMs.Value);
                }

                _preRollStartUtc = DateTime.UtcNow.AddMilliseconds(-Math.Max(0, status.ElapsedMs));
            }
        }

        if (activity is EngineActivity.Recording or EngineActivity.CountdownRecording)
        {
            if (!_recChromeTimer.IsEnabled)
            {
                _recChromeTimer.Start();
            }
        }
        else
        {
            if (_recChromeTimer.IsEnabled)
            {
                _recChromeTimer.Stop();
            }

            _liveRecordingProgressMs = 0;
            _lastRecElapsedText = string.Empty;
            _lastPreRollRemainingText = string.Empty;
        }
    }

    private void OnEngineStatusChanged(object? sender, EngineStatus status)
    {
        if (status is null)
        {
            return;
        }

        _dispatcher.BeginInvoke(new Action(() =>
        {
            _pendingStatus = status;
            var activityChanged = status.Activity != _status.Activity;
            var since = (DateTime.UtcNow - _lastStatusApplyUtc).TotalMilliseconds;
            if (activityChanged || !status.IsActive || since >= 95)
            {
                ApplyStatus(status);
            }
            else if (!_statusTimer.IsEnabled)
            {
                _statusTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(10, 100 - since));
                _statusTimer.Start();
            }
        }), DispatcherPriority.Render);
    }

    private void OnEnginePointCaptured(object? sender, PointCapturedEventArgs e)
    {
        var point = e.Position;
        _dispatcher.BeginInvoke(new Action(() => HandlePointCaptured(point)));
    }

    private void OnEngineRecordingProgress(object? sender, RecordingProgressEventArgs e)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            // Keep the tab-strip REC timer live even before a draft/progress is applied.
            if (e.ElapsedMs > _liveRecordingProgressMs)
            {
                _liveRecordingProgressMs = e.ElapsedMs;
            }

            if (IsRecording)
            {
                UpdateRecChromeLiveTexts();
            }

            var owner = _recordingOwner ?? Macro;
            var live = SafeLiveStatus();
            if (live is not null && live.Activity != EngineActivity.Recording && !owner.HasRecordingDraft)
            {
                // A progress snapshot queued behind the completion of an already-finished recording.
                return;
            }

            if (_recordingCompletedPending && !owner.HasRecordingDraft)
            {
                // Progress queued behind the completion of the same recording.
                return;
            }

            _recordingOwner = owner;
            EnsureRecordingUi();
            _recordingOwner?.HandleRecordingProgress(e);
        }));
    }

    private void OnEngineRecordingCompleted(object? sender, RecordingCompletedEventArgs e)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            var owner = _recordingOwner ?? Macro;
            _recordingOwner = null;
            var isCurrentOwner = ReferenceEquals(owner, Macro);
            if (isCurrentOwner)
            {
                _recordingCompletedPending = true;
            }

            var liveBefore = SafeLiveStatus();

            if (isCurrentOwner && e.Actions is { Count: > 0 } && !owner.HasRecordingDraft
                && (liveBefore is null || liveBefore.Activity != EngineActivity.Recording))
            {
                // Recording began and ended before the UI observed a Recording status: still show/open the Macro tab
                // for the saved macro (bypassing the recording tab guard because recording has already stopped).
                _bypassTabGuard = true;
                try
                {
                    SelectedTab = 1;
                }
                finally
                {
                    _bypassTabGuard = false;
                }
            }

            owner.HandleRecordingCompleted(e);

            if (isCurrentOwner)
            {
                // Reflect the engine's live state immediately; the throttled status update may still be queued behind us.
                var live = SafeLiveStatus();
                if (live is not null && live.Activity != _status.Activity)
                {
                    ApplyStatus(live);
                }
                else if (live is not null && live.Activity != EngineActivity.Recording)
                {
                    _recordingCompletedPending = false;
                }

                ApplyActiveWorkspace();
            }
        }));
    }

    /// <summary>
    /// Makes sure a recording (including one started by the global F7 hotkey from any tab) has the Macro tab open
    /// and its live in-memory draft selected. Safe to call repeatedly while recording.
    /// </summary>
    private void EnsureRecordingUi()
    {
        _recordingOwner ??= Macro;
        if (!ReferenceEquals(_recordingOwner, Macro))
        {
            if (!_recordingOwner.HasRecordingDraft)
            {
                _recordingOwner.HandleRecordingStarted();
            }

            return;
        }

        if (!_bypassTabGuard && _selectedTab != 1)
        {
            _bypassTabGuard = true;
            try
            {
                SelectedTab = 1;
            }
            finally
            {
                _bypassTabGuard = false;
            }
        }

        if (!Macro.HasRecordingDraft)
        {
            // Flush any pending pre-recording edits before the draft enters the in-memory macro list.
            FlushSave();
            Macro.HandleRecordingStarted();
            ApplyActiveWorkspace();
        }
    }

    private void HandlePointCaptured(CursorPoint point)
    {
        if (_selectedTab == 1)
        {
            if (Macro.TryCaptureFixedPoint(point))
            {
                AppendLog("info", $"macro click point · {point.X}, {point.Y}");
            }
            else
            {
                ShowToast("Select a mouse click action first.", ToastKind.Info);
            }

            return;
        }

        var clicker = _activeProfile.Clicker;
        clicker.FixedX = point.X;
        clicker.FixedY = point.Y;
        clicker.HasFixedPoint = true;
        clicker.PositionMode = PositionMode.FixedPoint;

        Clicker.OnFixedPointCaptured(point.X, point.Y);
        SelectedTab = 0;
        ConfigureEngine();
        SaveNow();
        ShowToast($"Fixed point set to {point.X}, {point.Y}", ToastKind.Success);
        AppendLog("info", $"fixed point · {point.X}, {point.Y}");
    }

    private void ApplyStatus(EngineStatus status)
    {
        if (status.Activity is EngineActivity.Recording or EngineActivity.CountdownRecording)
        {
            // Drop a stale queued recording/pre-roll update once the engine has already moved on.
            var live = SafeLiveStatus();
            if (live is not null && live.Activity != status.Activity)
            {
                status = live;
            }
        }

        _pendingStatus = null;
        var previous = _status;
        _status = status;
        _lastStatusApplyUtc = DateTime.UtcNow;
        UpdateChromeState(previous, status);

        if (status.IsError && !string.IsNullOrWhiteSpace(status.Message) && status.Message != _lastErrorToast)
        {
            _lastErrorToast = status.Message;
            ShowToast(status.Message!, ToastKind.Error);
        }
        else if (!status.IsError)
        {
            _lastErrorToast = null;
        }

        TrackRunTransitions(previous, status);

        NotifyStatusChanged();
        Clicker.OnStatusChanged(status);
        Macro.OnStatusChanged(status);
        RaiseTrayState();
        RelayCommand.Requery();

        if (status.Activity == EngineActivity.CountdownRecording)
        {
            _recordingCompletedPending = false;
            if (previous.Activity != EngineActivity.CountdownRecording)
            {
                // Optional pre-roll started (possibly by F7 from another tab): open Macro, but do NOT create a draft yet.
                EnsurePreRollUi();
            }
        }
        else if (status.Activity == EngineActivity.Recording)
        {
            // F7 (global hotkey) starts recording immediately from any tab: open Macro and show the live draft.
            // Skip a stale Recording snapshot that was queued behind the recording's completion.
            if (!_recordingCompletedPending)
            {
                EnsureRecordingUi();
            }
        }
        else
        {
            _recordingCompletedPending = false;
            if (previous.Activity == EngineActivity.CountdownRecording)
            {
                // Pre-roll cancelled (or finished without entering Recording): re-arm Macro with the selected macro.
                ApplyActiveWorkspace();
            }
        }
    }

    /// <summary>
    /// Pre-roll (CountdownRecording): switch to Macro via the internal bypass, log-friendly, and keep the engine
    /// workspace armed on the selected macro. No recording draft is created until the engine enters Recording.
    /// </summary>
    private void EnsurePreRollUi()
    {
        if (!_bypassTabGuard && _selectedTab != 1)
        {
            _bypassTabGuard = true;
            try
            {
                SelectedTab = 1;
            }
            finally
            {
                _bypassTabGuard = false;
            }
        }

        ApplyActiveWorkspace();
        OnPropertyChanged(nameof(ArmedToolText));
    }

    private void NotifyStatusChanged()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsRecordingInProgress));
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(IsRecordingPreRoll));
        OnPropertyChanged(nameof(ShowMacroTabLabel));
        OnPropertyChanged(nameof(RecElapsedText));
        OnPropertyChanged(nameof(RecChromeText));
        OnPropertyChanged(nameof(PreRollRemainingText));
        OnPropertyChanged(nameof(PreRollChromeText));
        OnPropertyChanged(nameof(ArmedToolText));
        OnPropertyChanged(nameof(ClickerActive));
        OnPropertyChanged(nameof(ClickerPaused));
        OnPropertyChanged(nameof(CanStopAll));
        OnPropertyChanged(nameof(ShowClickerTabDot));
        OnPropertyChanged(nameof(ShowMacroTabDot));
        OnPropertyChanged(nameof(StatusPillKind));
        OnPropertyChanged(nameof(StatusPillText));
        OnPropertyChanged(nameof(HudStateText));
        OnPropertyChanged(nameof(HudShowsClicks));
        OnPropertyChanged(nameof(HudCaptionText));
        OnPropertyChanged(nameof(HudProfileName));
        OnPropertyChanged(nameof(HudTimerText));
        OnPropertyChanged(nameof(ActiveModeText));
        OnPropertyChanged(nameof(TriggerHint));
        NotifySaveState();
        OnPropertyChanged(nameof(TrayTooltip));
    }

    private void NotifySaveState()
    {
        OnPropertyChanged(nameof(ContextInfo));
        OnPropertyChanged(nameof(ContextSaveState));
    }

    private void RaiseTrayState() => TrayStateChanged?.Invoke(this, EventArgs.Empty);

    // ------------------------------------------------------------------
    // Telemetry: OUTPUT log, run history and lifecycle logging
    // ------------------------------------------------------------------

    public void AppendLog(string kind, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => AppendLog(kind, message)));
            return;
        }

        LogEntries.Add(new LogEntryViewModel(kind, kind, message, DateTime.Now));
        while (LogEntries.Count > MaxLogLines)
        {
            LogEntries.RemoveAt(0);
        }
    }

    private void ClearLog() => LogEntries.Clear();

    public void AddHistoryEntry(RunHistoryEntry entry)
    {
        _settings.RecentRuns.Insert(0, entry);
        while (_settings.RecentRuns.Count > HistoryLimits.MaxEntries)
        {
            _settings.RecentRuns.RemoveAt(_settings.RecentRuns.Count - 1);
        }

        RecentRuns.Insert(0, new RunHistoryEntryViewModel(entry));
        while (RecentRuns.Count > HistoryLimits.MaxEntries)
        {
            RecentRuns.RemoveAt(RecentRuns.Count - 1);
        }

        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistoryEmpty));
        SaveSettingsNow();
        RelayCommand.Requery();
    }

    private void ClearHistory()
    {
        if (RecentRuns.Count == 0)
        {
            return;
        }

        RecentRuns.Clear();
        _settings.RecentRuns.Clear();
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistoryEmpty));
        SaveSettingsNow();
        RelayCommand.Requery();
    }

    private static string BuildIdleHotkeyHint(string? clickerKey, string? captureKey, string? recordKey)
    {
        var parts = new List<string>(3);
        if (clickerKey is not null) parts.Add($"{clickerKey} start/stop");
        if (captureKey is not null) parts.Add($"{captureKey} capture");
        if (recordKey is not null) parts.Add($"{recordKey} record");
        return parts.Count > 0 ? string.Join(" · ", parts) : "No global hotkeys";
    }

    private string BuildProfileReadyLog()
    {
        var config = _activeProfile.Clicker;
        var interval = config.IntervalMs > 0 ? config.IntervalMs : 1;
        return $"profile {_activeProfile.Name} · {interval:0.##} ms · {1000.0 / interval:0.0} CPS";
    }

    private string ClickerActivationText() => _activeProfile.Clicker.ActivationMode == ClickerActivationMode.Hold ? "hold" : "toggle";

    private string ClickerRepeatText()
    {
        var config = _activeProfile.Clicker;
        return config.RepeatMode switch
        {
            RepeatMode.FixedCount => $"until {Math.Max(1, config.RepeatCount):N0} clicks",
            RepeatMode.FixedDuration => $"for {Math.Max(0.1, config.RepeatDurationSeconds):0.#} s",
            _ => "until stopped",
        };
    }

    private void CaptureClickerRunTargets(EngineStatus status)
    {
        var config = _activeProfile.Clicker;
        _runMode = "Auto Clicker";
        _runTargetName = string.Empty;
        _runTargetClicks = status.TargetClicks ?? (config.RepeatMode == RepeatMode.FixedCount ? config.RepeatCount : null);
        _runTargetDurationMs = status.TargetDurationMs ?? (config.RepeatMode == RepeatMode.FixedDuration ? config.RepeatDurationSeconds * 1000.0 : null);
    }

    private void CaptureMacroRun(EngineStatus status)
    {
        _runMode = "Macro";
        _runTargetName = status.Detail ?? string.Empty;
        var macro = _activeProfile.Macros.FirstOrDefault(m => string.Equals(m.Name, _runTargetName, StringComparison.Ordinal));
        _runLoopMacro = macro?.PlaybackMode == MacroPlaybackMode.LoopUntilStopped;
        _runMacroExpectedMs = 0;
        if (macro is not null && macro.Type == MacroType.Recorded)
        {
            var speed = macro.PlaybackSpeed > 0.05 ? macro.PlaybackSpeed : 1.0;
            var iteration = macro.IterationDurationMs / speed;
            _runMacroExpectedMs = macro.PlaybackMode switch
            {
                MacroPlaybackMode.Once => iteration,
                MacroPlaybackMode.RepeatCount => iteration * Math.Max(1, macro.RepeatCount),
                _ => 0,
            };
        }
    }

    private string MacroStartText(EngineStatus status)
    {
        var name = string.IsNullOrWhiteSpace(status.Detail) ? "macro" : status.Detail!;
        var macro = _activeProfile.Macros.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal));
        if (macro is null)
        {
            return $"macro · {name}";
        }

        var mode = macro.PlaybackMode switch
        {
            MacroPlaybackMode.Once => "once",
            MacroPlaybackMode.RepeatCount => $"repeat {Math.Max(1, macro.RepeatCount)}×",
            _ => "loop",
        };
        var speed = macro.PlaybackSpeed > 0.05 ? macro.PlaybackSpeed : 1.0;
        return $"macro · {name} · {mode} · {speed:0.##}×";
    }

    private void TrackRunTransitions(EngineStatus previous, EngineStatus status)
    {
        var prev = previous.Activity;
        var next = status.Activity;

        // Pause / resume keeps Activity = RunningMacro.
        if (prev == EngineActivity.RunningMacro && next == EngineActivity.RunningMacro)
        {
            var name = string.IsNullOrWhiteSpace(status.Detail) ? "macro" : status.Detail!;
            if (!previous.IsPaused && status.IsPaused)
            {
                AppendLog("warn", $"macro · {name} paused");
            }
            else if (previous.IsPaused && !status.IsPaused)
            {
                AppendLog("start", $"macro · {name} resumed");
            }

            return;
        }

        if (prev == next)
        {
            if (next == EngineActivity.Error
                && !string.IsNullOrWhiteSpace(status.Message)
                && !string.Equals(previous.Message, status.Message, StringComparison.Ordinal))
            {
                AppendLog("error", status.Message!);
            }

            return;
        }

        // Leaving an active activity: finalise run history and log the result.
        switch (prev)
        {
            case EngineActivity.CountdownClicker:
                if (next == EngineActivity.Error)
                {
                    AppendLog("error", string.IsNullOrWhiteSpace(status.Message) ? "clicker countdown failed" : status.Message!);
                }
                else if (next != EngineActivity.RunningClicker)
                {
                    // Countdown finished when activity becomes RunningClicker; anything else means it was cancelled.
                    AppendLog("stop", "clicker countdown cancelled");
                }

                break;

            case EngineActivity.RunningClicker:
                FinishClickerRun(previous, status);
                break;

            case EngineActivity.RunningMacro:
                FinishMacroRun(previous, status);
                break;

            case EngineActivity.HoldToRepeat:
                FinishHoldRun(previous, status);
                break;

            case EngineActivity.CountdownRecording:
                if (next == EngineActivity.Error)
                {
                    AppendLog("error", string.IsNullOrWhiteSpace(status.Message) ? "recording pre-roll failed" : status.Message!);
                }
                else if (next == EngineActivity.Idle)
                {
                    AppendLog("stop", "recording pre-roll cancelled");
                }

                break;

            case EngineActivity.Recording:
                if (next == EngineActivity.Error)
                {
                    AppendLog("error", string.IsNullOrWhiteSpace(status.Message) ? "recording failed" : status.Message!);
                }

                break;

            case EngineActivity.Error:
                if (next == EngineActivity.Idle)
                {
                    AppendLog("ready", "idle");
                }

                break;
        }

        // Entering a new activity.
        switch (next)
        {
            case EngineActivity.CountdownClicker:
                CaptureClickerRunTargets(status);
                _runStartedAt = DateTime.Now;
                AppendLog("start", $"clicker · countdown {_activeProfile.Clicker.StartDelaySeconds}s · {ClickerActivationText()} · {ClickerRepeatText()}");
                break;

            case EngineActivity.RunningClicker:
                if (prev != EngineActivity.CountdownClicker)
                {
                    CaptureClickerRunTargets(status);
                    _runStartedAt = DateTime.Now;
                    AppendLog("start", $"clicker · {ClickerActivationText()} · {ClickerRepeatText()}");
                }

                break;

            case EngineActivity.RunningMacro:
                CaptureMacroRun(status);
                _runStartedAt = DateTime.Now;
                AppendLog("start", MacroStartText(status));
                break;

            case EngineActivity.HoldToRepeat:
                _runMode = "Hold-to-Repeat";
                _runTargetName = status.Detail ?? string.Empty;
                _runStartedAt = DateTime.Now;
                AppendLog("start", string.IsNullOrWhiteSpace(status.Detail) ? "hold-to-repeat · started" : $"hold-to-repeat · {status.Detail}");
                break;

            case EngineActivity.CountdownRecording:
                var preRollSeconds = status.TargetDurationMs is > 0
                    ? status.TargetDurationMs.Value / 1000.0
                    : Math.Max(0, _settings.RecordingPreRollSeconds);
                AppendLog("record", $"pre-roll started · {preRollSeconds:0.#} s");
                break;

            case EngineActivity.Recording:
                AppendLog("record", $"recording · profile {_activeProfile.Name}");
                break;

            case EngineActivity.Error:
                if (!string.IsNullOrWhiteSpace(status.Message))
                {
                    AppendLog("error", status.Message!);
                }

                break;
        }
    }

    private void FinishClickerRun(EngineStatus previous, EngineStatus status)
    {
        var clicks = Math.Max(previous.ClickCount, status.ClickCount);
        var elapsed = Math.Max(previous.ElapsedMs, status.ElapsedMs);
        var targetClicks = status.TargetClicks ?? previous.TargetClicks ?? _runTargetClicks;
        var targetDuration = status.TargetDurationMs ?? previous.TargetDurationMs ?? _runTargetDurationMs;

        var outcome = status.IsError ? "Error" : "Stopped";
        if (!status.IsError)
        {
            if (targetClicks is > 0 && clicks >= targetClicks.Value)
            {
                outcome = "Completed";
            }
            else if (targetDuration is > 0 && elapsed + 60.0 >= targetDuration.Value)
            {
                outcome = "Completed";
            }
        }

        var (avg, peak) = Clicker.CaptureRunStats(clicks, elapsed);
        AddHistoryEntry(new RunHistoryEntry
        {
            StartedAt = _runStartedAt,
            EndedAt = DateTimeOffset.Now,
            Mode = "Auto Clicker",
            ProfileName = _activeProfile.Name,
            ClickCount = clicks,
            DurationMs = elapsed,
            AverageCps = avg,
            PeakCps = peak,
            Outcome = outcome,
        });

        if (status.IsError)
        {
            AppendLog("error", string.IsNullOrWhiteSpace(status.Message) ? "clicker stopped with an error" : status.Message!);
        }
        else if (outcome == "Completed")
        {
            AppendLog("done", $"clicks {clicks:N0} · {elapsed / 1000.0:0.0} s · avg {avg:0.0} cps · peak {peak:0.0} cps");
        }
        else
        {
            AppendLog("stop", $"stopped · {clicks:N0} clicks · {elapsed / 1000.0:0.0} s · avg {avg:0.0} cps");
        }
    }

    private void FinishMacroRun(EngineStatus previous, EngineStatus status)
    {
        var elapsed = Math.Max(previous.ElapsedMs, status.ElapsedMs);
        var name = string.IsNullOrWhiteSpace(previous.Detail) ? _runTargetName : previous.Detail!;
        var outcome = status.IsError ? "Error" : "Stopped";
        if (!status.IsError && !_runLoopMacro && _runMacroExpectedMs > 0
            && elapsed + Math.Max(90.0, _runMacroExpectedMs * 0.06) >= _runMacroExpectedMs)
        {
            outcome = "Completed";
        }

        AddHistoryEntry(new RunHistoryEntry
        {
            StartedAt = _runStartedAt,
            EndedAt = DateTimeOffset.Now,
            Mode = "Macro",
            ProfileName = _activeProfile.Name,
            TargetName = name,
            ClickCount = 0,
            DurationMs = elapsed,
            AverageCps = 0,
            PeakCps = 0,
            Outcome = outcome,
        });

        if (status.IsError)
        {
            AppendLog("error", string.IsNullOrWhiteSpace(status.Message) ? $"macro · {name} stopped with an error" : status.Message!);
        }
        else if (outcome == "Completed")
        {
            AppendLog("done", $"macro · {name} · finished in {elapsed / 1000.0:0.0} s");
        }
        else
        {
            AppendLog("stop", $"macro · {name} · stopped after {elapsed / 1000.0:0.0} s");
        }
    }

    private void FinishHoldRun(EngineStatus previous, EngineStatus status)
    {
        var clicks = Math.Max(previous.ClickCount, status.ClickCount);
        var elapsed = Math.Max(previous.ElapsedMs, status.ElapsedMs);
        var name = string.IsNullOrWhiteSpace(previous.Detail) ? _runTargetName : previous.Detail!;
        var avg = elapsed > 0.001 ? clicks / (elapsed / 1000.0) : 0;
        var outcome = status.IsError ? "Error" : "Stopped";

        AddHistoryEntry(new RunHistoryEntry
        {
            StartedAt = _runStartedAt,
            EndedAt = DateTimeOffset.Now,
            Mode = "Hold-to-Repeat",
            ProfileName = _activeProfile.Name,
            TargetName = name,
            ClickCount = clicks,
            DurationMs = elapsed,
            AverageCps = avg,
            PeakCps = avg,
            Outcome = outcome,
        });

        if (status.IsError)
        {
            AppendLog("error", string.IsNullOrWhiteSpace(status.Message) ? $"hold-to-repeat · {name} stopped with an error" : status.Message!);
        }
        else
        {
            AppendLog("stop", $"hold-to-repeat · {name} · {clicks:N0} presses · {elapsed / 1000.0:0.0} s");
        }
    }

    // ------------------------------------------------------------------
    // Saving
    // ------------------------------------------------------------------

    public void MarkDirty(string? dirtyMacroId = null)
    {
        if (dirtyMacroId is not null)
        {
            _dirtyMacros.Add(dirtyMacroId);
        }

        _dirty = true;
        NotifySaveState();
        OnPropertyChanged(nameof(ContextHudOrMacro));
        if (_persistenceEnabled)
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }

    /// <summary>Debounced autosave entry point (restarts the 400 ms timer).</summary>
    public void ScheduleSave(string? dirtyMacroId = null) => MarkDirty(dirtyMacroId);

    public void SaveNow()
    {
        _saveTimer.Stop();
        FlushSave();
    }

    public void FlushSave()
    {
        _saveTimer.Stop();

        // Never write the transient in-memory recording draft to disk; pending saves run after recording resolves.
        if (_macro?.HasRecordingDraft == true)
        {
            return;
        }

        if (!_persistenceEnabled || _store is null)
        {
            if (_dirty)
            {
                _dirty = false;
                NotifySaveState();
            }

            return;
        }

        if (!_dirty)
        {
            return;
        }

        try
        {
            _activeProfile.UpdatedAt = DateTimeOffset.UtcNow;
            _store.SaveProfile(_activeProfile);
            foreach (var macroId in _dirtyMacros.ToList())
            {
                var macro = _activeProfile.Macros.FirstOrDefault(m => m.Id == macroId);
                if (macro is not null)
                {
                    _store.SaveMacro(_activeProfile.Id, macro);
                }
            }

            _dirtyMacros.Clear();
            _dirty = false;
        }
        catch (Exception ex)
        {
            _dirtyMacros.Clear();
            _dirty = false;
            ShowToast("Couldn't save changes: " + ex.Message, ToastKind.Error);
        }

        NotifySaveState();
    }

    /// <summary>Immediately persists a profile (used for newly created copies).</summary>
    public void SaveProfileImmediate(AppProfile profile)
    {
        if (!_persistenceEnabled || _store is null)
        {
            return;
        }

        try
        {
            profile.UpdatedAt = DateTimeOffset.UtcNow;
            _store.SaveProfile(profile);
            foreach (var macro in profile.Macros)
            {
                _store.SaveMacro(profile.Id, macro);
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't save the profile: " + ex.Message, ToastKind.Error);
        }
    }

    public void SaveSettingsNow()
    {
        if (!_persistenceEnabled || _store is null)
        {
            return;
        }

        try
        {
            _store.SaveSettings(_settings);
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't save settings: " + ex.Message, ToastKind.Error);
        }
    }

    public void ApplyThemeFromSettings()
    {
        // Keep the optional custom accent in sync with the selected theme (live-applied by ThemeService).
        ThemeService.SetAccentOverride(_settings.AccentColorOverride);
        ThemeService.Apply(_settings.Theme);
    }

    public void OnTraySettingsChanged()
    {
        RaiseTrayState();
        RelayCommand.Requery();
    }

    /// <summary>Applies a theme live, persists it and syncs the Settings dropdown/palette preview and status bar.</summary>
    public void SetTheme(ThemePreference preference)
    {
        if (_settings.Theme != preference)
        {
            _settings.Theme = preference;
            ApplyThemeFromSettings();
            SaveSettingsNow();
        }

        Preferences?.SyncThemeFromSettings();
        OnPropertyChanged(nameof(ThemeName));
    }

    /// <summary>Shows or hides the optional mini HUD and persists the preference.</summary>
    public void SetShowMiniHud(bool show)
    {
        if (_settings.ShowMiniHud == show)
        {
            return;
        }

        _settings.ShowMiniHud = show;
        SaveSettingsNow();
        OnPropertyChanged(nameof(IsHudEnabled));
        OnPropertyChanged(nameof(ContextHudOrMacro));
        NotifyHudOptionsChanged();
        Preferences?.SyncShowMiniHud();
        MiniHudVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void OpenDataFolder()
    {
        var directory = _store?.DataDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            ShowToast("The data folder isn't available this session.", ToastKind.Warning);
            return;
        }

        try
        {
            System.IO.Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't open the data folder: " + ex.Message, ToastKind.Error);
        }
    }

    // ------------------------------------------------------------------
    // Engine actions driven by the UI
    // ------------------------------------------------------------------

    public void StopAllFromUi() => ExecuteStopAll();

    private void ExecuteStopAll()
    {
        try
        {
            if (_status.IsError)
            {
                _engine.ClearError();
            }
            else
            {
                _engine.StopAll();
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't stop automation: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>
    /// Starts or stops the clicker. Explicit commands (palette, tray) first switch to the Auto Clicker tab,
    /// which stops any other running tool and re-arms the clicker workspace so the primary hotkey stays valid.
    /// </summary>
    public void StartClickerFromUi()
    {
        if (ClickerActive)
        {
            try
            {
                _engine.StopClicker();
            }
            catch (Exception ex)
            {
                ShowToast("Couldn't stop the clicker: " + ex.Message, ToastKind.Error);
            }

            return;
        }

        if (IsRecordingInProgress)
        {
            ShowToast(_status.Activity == EngineActivity.CountdownRecording
                ? "Cancel the pre-roll before switching tabs."
                : "Stop recording before switching tabs.", ToastKind.Warning);
            return;
        }

        if (_selectedTab != 0)
        {
            SelectedTab = 0;
            if (_selectedTab != 0)
            {
                return;
            }
        }

        if (!Clicker.CanStart)
        {
            ShowToast(Clicker.ValidationSummary ?? "Fix the highlighted settings before starting.", ToastKind.Warning);
            return;
        }

        FlushSave();
        ConfigureEngine();

        try
        {
            if (_status.IsActive)
            {
                _engine.StopAll();
                ConfigureEngine();
            }

            if (_status.IsError || _engine.Status.IsError)
            {
                _engine.ClearError();
            }

            if (!_engine.StartClicker())
            {
                var s = SafeStatus();
                var message = !string.IsNullOrWhiteSpace(s.Message)
                    ? s.Message!
                    : "Clicker couldn't start. Check settings.";
                Clicker.ShowEngineError(message);
                ShowToast(message, ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't start the clicker: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Starts or stops the clicker from the tray icon (always operates the Auto Clicker workspace).</summary>
    public void TrayToggleClicker()
    {
        if (ClickerActive)
        {
            try
            {
                _engine.StopClicker();
            }
            catch (Exception ex)
            {
                ShowToast("Couldn't stop the clicker: " + ex.Message, ToastKind.Error);
            }

            return;
        }

        if (IsRecordingInProgress)
        {
            ShowToast(_status.Activity == EngineActivity.CountdownRecording
                ? "Cancel the pre-roll before switching tabs."
                : "Stop recording before switching tabs.", ToastKind.Warning);
            return;
        }

        if (_selectedTab != 0)
        {
            SelectedTab = 0;
            if (_selectedTab != 0)
            {
                return;
            }
        }

        ConfigureEngine();
        try
        {
            if (_status.IsActive)
            {
                _engine.StopAll();
                ConfigureEngine();
            }

            if (_status.IsError || _engine.Status.IsError)
            {
                _engine.ClearError();
            }

            var validation = SafeClickerValidation(_activeProfile.Clicker);
            if (validation is not null && !validation.IsValid)
            {
                Clicker.ShowEngineError(validation.ErrorSummary);
                ShowToast("Can't start the clicker: " + validation.ErrorSummary, ToastKind.Warning);
                return;
            }

            if (!_engine.ToggleClicker())
            {
                var s = SafeStatus();
                if (!string.IsNullOrWhiteSpace(s.Message))
                {
                    ShowToast(s.Message!, ToastKind.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't toggle the clicker: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>
    /// Starts recording immediately (no countdown) or stops an active recording.
    /// Recording can be started from any tab: the UI switches to Macro and shows the live draft.
    /// </summary>
    public void ToggleRecordingFromUi()
    {
        try
        {
            if (_status.Activity is EngineActivity.Recording or EngineActivity.CountdownRecording || Macro.HasRecordingDraft)
            {
                // Stops a recording or cancels the pre-roll (engine handles both).
                _engine.StopRecording();
                return;
            }

            FlushSave();
            ConfigureEngine();

            if (_status.IsActive)
            {
                _engine.StopAll();
            }

            if (_status.IsError || _engine.Status.IsError)
            {
                _engine.ClearError();
            }

            _recordingOwner = null;
            _recordingCompletedPending = false;
            if (!_engine.StartRecording())
            {
                var s = SafeStatus();
                if (!string.IsNullOrWhiteSpace(s.Message))
                {
                    ShowToast(s.Message!, ToastKind.Warning);
                }
                else
                {
                    ShowToast("Recording couldn't start.", ToastKind.Warning);
                }

                return;
            }

            var live = SafeLiveStatus();
            if (live is not null && live.Activity == EngineActivity.CountdownRecording)
            {
                // Pre-roll configured: show Macro + PRE-ROLL chrome, but no draft until Recording actually starts.
                ApplyStatus(live);
            }
            else
            {
                EnsureRecordingUi();
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't toggle recording: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>
    /// Plays or stops a macro. Explicit commands select the macro and switch to the Macro tab first
    /// (stopping any other running tool and re-arming the macro workspace) so nothing stays disarmed.
    /// </summary>
    public void PlayMacroFromUi(MacroDefinition macro)
    {
        try
        {
            if (_status.Activity == EngineActivity.RunningMacro && _status.Detail == macro.Name)
            {
                _engine.StopMacro();
                return;
            }

            if (IsRecordingInProgress)
            {
                ShowToast(_status.Activity == EngineActivity.CountdownRecording
                    ? "Cancel the pre-roll before starting playback."
                    : "Stop recording before starting playback.", ToastKind.Warning);
                return;
            }

            if (macro.Type == MacroType.HoldToRepeat)
            {
                return;
            }

            if (!Macro.SelectMacroById(macro.Id))
            {
                ShowToast("That macro no longer exists.", ToastKind.Warning);
                return;
            }

            if (_selectedTab != 1)
            {
                SelectedTab = 1;
                if (_selectedTab != 1)
                {
                    return;
                }
            }

            var validation = SafeMacroValidation(macro);
            if (validation is not null && !validation.IsValid)
            {
                ShowToast(validation.ErrorSummary, ToastKind.Warning);
                return;
            }

            FlushSave();
            ConfigureEngine();

            if (_status.Activity == EngineActivity.RunningMacro && _status.Detail != macro.Name)
            {
                _engine.StopMacro();
            }
            else if (_status.IsActive)
            {
                _engine.StopAll();
                ConfigureEngine();
            }

            if (_status.IsError || _engine.Status.IsError)
            {
                _engine.ClearError();
            }

            if (!_engine.ToggleMacro(macro.Id))
            {
                var s = SafeStatus();
                var message = !string.IsNullOrWhiteSpace(s.Message)
                    ? s.Message!
                    : "Playback couldn't start. Check the macro.";
                ShowToast(message, ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't start playback: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Pauses or resumes recorded macro playback.</summary>
    public void ToggleMacroPauseFromUi()
    {
        try
        {
            if (_status.Activity != EngineActivity.RunningMacro)
            {
                return;
            }

            _engine.ToggleMacroPause();
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't pause or resume playback: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Pauses or resumes the active clicker or recorded macro playback.</summary>
    public void TogglePauseFromUi()
    {
        try
        {
            if (_status.Activity is not (EngineActivity.RunningMacro or EngineActivity.RunningClicker))
            {
                return;
            }

            _engine.TogglePause();
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't pause or resume: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Stops recorded macro playback, hold-to-repeat, or hold-key.</summary>
    public void StopMacroFromUi()
    {
        try
        {
            if (_status.Activity is EngineActivity.RunningMacro or EngineActivity.HoldToRepeat or EngineActivity.HoldKey)
            {
                _engine.StopMacro();
            }
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't stop playback: " + ex.Message, ToastKind.Error);
        }
    }

    // ------------------------------------------------------------------
    // Command palette
    // ------------------------------------------------------------------

    public void OpenCommandPalette()
    {
        if (IsDialogOpen)
        {
            return;
        }

        IsShortcutOverlayOpen = false;
        CommandPalette.Open(BuildPaletteCommands());
    }

    /// <summary>Builds the palette commands from the current state (rebuilt every time the palette opens).</summary>
    public List<PaletteCommand> BuildPaletteCommands()
    {
        var list = new List<PaletteCommand>();

        // Navigate
        list.Add(new PaletteCommand("Go to Auto Clicker", "Navigate", "clicker monitor configuration tab", SymbolRegular.CursorClick20, () => SelectedTab = 0, "Ctrl+1", "nav.clicker"));
        list.Add(new PaletteCommand("Go to Macro", "Navigate", "timeline explorer inspector tab", SymbolRegular.Keyboard20, () => SelectedTab = 1, "Ctrl+2", "nav.macro"));
        list.Add(new PaletteCommand("Go to Settings", "Navigate", "appearance hotkeys application data tab", SymbolRegular.Settings20, () => SelectedTab = 2, "Ctrl+3", "nav.settings"));

        // Automation
        list.Add(new PaletteCommand(
            "Start/Stop Auto Clicker",
            "Automation",
            "start stop clicker toggle hold run" + (ClickerActive ? " stop clicker" : " start clicker"),
            ClickerActive ? SymbolRegular.Stop20 : SymbolRegular.Play20,
            () => StartClickerFromUi(),
            FormatOrNull(_activeProfile.StartStopClickerHotkey),
            "automation.clicker"));
        list.Add(new PaletteCommand("Stop All", "Automation", "halt emergency cancel stop all", SymbolRegular.Stop20, () => ExecuteStopAll(), null, "automation.stopAll"));
        list.Add(new PaletteCommand(
            "Start/Stop Recording",
            "Automation",
            "record macro capture start stop recording pre-roll cancel",
            SymbolRegular.Record20,
            () => ToggleRecordingFromUi(),
            FormatOrNull(_activeProfile.RecordHotkey),
            "automation.record"));
        if (_status.Activity == EngineActivity.Recording)
        {
            list.Add(new PaletteCommand(
                "Undo last recorded action",
                "Recording",
                "undo last captured action remove recording ctrl+z",
                SymbolRegular.ArrowCounterclockwise20,
                () => Macro.UndoLastRecordedAction(),
                "Ctrl+Z",
                "recording.undo"));
        }

        list.Add(new PaletteCommand(
            "Pause/Resume Active Automation",
            "Automation",
            "pause resume clicker macro playback toggle" + (IsPaused ? " resume" : " pause"),
            IsPaused ? SymbolRegular.Play20 : SymbolRegular.Pause20,
            () => TogglePauseFromUi(),
            FormatOrNull(_activeProfile.PauseResumeHotkey),
            "automation.pause"));
        list.Add(new PaletteCommand("Stop Macro Playback", "Automation", "stop macro playback halt", SymbolRegular.Stop20, () => StopMacroFromUi(), FormatOrNull(_activeProfile.StopMacroHotkey), "automation.stopMacro"));
        list.Add(new PaletteCommand(
            "Toggle Mini HUD",
            "Automation",
            "toggle show hide mini hud overlay always on top controller",
            SymbolRegular.PanelRight20,
            () => SetShowMiniHud(!_settings.ShowMiniHud),
            null,
            "automation.miniHud"));
        list.Add(new PaletteCommand("New Macro", "Automation", "create add macro empty", SymbolRegular.Add20, () =>
        {
            SelectedTab = 1;
            if (SelectedTab == 1 && !IsRecordingInProgress && Macro.NewMacroCommand.CanExecute(null))
            {
                Macro.NewMacroCommand.Execute(null);
            }
        }, null, "automation.newMacro"));
        list.Add(new PaletteCommand("New Hold-Key Macro", "Automation", "create add hold key macro press while held", SymbolRegular.Keyboard20, () =>
        {
            SelectedTab = 1;
            if (SelectedTab == 1 && !IsRecordingInProgress && Macro.NewHoldKeyMacroCommand.CanExecute(null))
            {
                Macro.NewHoldKeyMacroCommand.Execute(null);
            }
        }, null, "automation.newHoldKeyMacro"));

        // Help
        list.Add(new PaletteCommand(
            "Show keyboard shortcuts",
            "Help",
            "shortcuts keys cheat sheet hotkeys f1 question help overlay",
            SymbolRegular.Keyboard20,
            OpenShortcutOverlay,
            "F1",
            "help.shortcuts"));

        // Profiles
        foreach (var profile in Profiles.ToList())
        {
            var target = profile;
            var isCurrent = ReferenceEquals(target, _activeProfile);
            var title = isCurrent ? $"Switch profile: {target.Name} (current)" : $"Switch profile: {target.Name}";
            list.Add(new PaletteCommand(title, "Profiles", $"workspace profile switch {target.Name}", SymbolRegular.Person20, () => SwitchProfileFromPalette(target), null, $"profile.switch.{target.Id}"));
        }

        list.Add(new PaletteCommand("Export current profile…", "Profiles", "save share bundle acprofile export", SymbolRegular.ArrowExportLtr20, ExportActiveProfile, null, "profile.export"));
        list.Add(new PaletteCommand("Import profile bundle…", "Profiles", "load import acprofile bundle", SymbolRegular.ArrowImport20, ImportProfileBundle, null, "profile.import"));

        // Macros (up to 12 recorded macros in the active profile; omitted while recording / pre-roll)
        if (!IsRecordingInProgress)
        {
            foreach (var macro in _activeProfile.Macros.Where(m => m.Type == MacroType.Recorded).Take(12))
            {
                var target = macro;
                list.Add(new PaletteCommand($"Play macro: {target.Name}", "Macros", $"run replay macro {target.Name}", SymbolRegular.Play20, () => PlayMacroFromUi(target), null, $"macro.play.{target.Id}"));
            }
        }

        // Theme (all ten)
        foreach (var preference in ThemeCatalog.Order)
        {
            var target = preference;
            var name = ThemeCatalog.GetName(target);
            var title = _settings.Theme == target ? $"Theme: {name} (current)" : $"Theme: {name}";
            list.Add(new PaletteCommand(title, "Theme", $"theme appearance colour palette {name}", SymbolRegular.PaintBrush20, () => SetTheme(target), null, $"theme.{target}"));
        }

        // Data
        list.Add(new PaletteCommand("Open data folder", "Data", "folder explorer settings files data", SymbolRegular.FolderOpen20, OpenDataFolder, null, "data.openFolder"));

        return list;
    }

    private void SwitchProfileFromPalette(AppProfile target)
    {
        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before switching profiles.", ToastKind.Warning);
            return;
        }

        if (!ReferenceEquals(target, _activeProfile) && Profiles.Contains(target))
        {
            SwitchProfile(target);
            SelectedProfile = target;
            OnPropertyChanged(nameof(SelectedProfile));
        }
    }

    // ------------------------------------------------------------------
    // Profile bundles (.acprofile)
    // ------------------------------------------------------------------

    private void ExportActiveProfile()
    {
        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before exporting a profile.", ToastKind.Warning);
            return;
        }

        FlushSave();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export profile bundle",
            Filter = "Keyline profile bundle (*.acprofile)|*.acprofile",
            DefaultExt = ".acprofile",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = SanitizeFileName(_activeProfile.Name) + ".acprofile",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            ProfileBundleService.Export(_activeProfile, dialog.FileName);
            ShowToast($"Exported profile '{_activeProfile.Name}'.", ToastKind.Success);
            AppendLog("info", $"exported profile · {_activeProfile.Name}");
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't export the profile: " + ex.Message, ToastKind.Error);
            AppendLog("error", "profile export failed · " + ex.Message);
        }
    }

    private void ImportProfileBundle()
    {
        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before changing profiles.", ToastKind.Warning);
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import profile bundle",
            Filter = "Keyline profile bundle (*.acprofile)|*.acprofile|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        AppProfile imported;
        try
        {
            imported = ProfileBundleService.Import(dialog.FileName);
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't import the profile: " + ex.Message, ToastKind.Error);
            AppendLog("error", "profile import failed · " + ex.Message);
            return;
        }

        if (imported is null)
        {
            ShowToast("The selected file didn't contain a profile bundle.", ToastKind.Error);
            return;
        }

        imported.IsBuiltIn = false;
        if (string.IsNullOrWhiteSpace(imported.Name))
        {
            imported.Name = "Imported profile";
        }

        imported.Name = UniqueProfileName(imported.Name.Trim());

        // Make sure the imported profile has a fresh, unique id even if the bundle reused one.
        if (string.IsNullOrEmpty(imported.Id) || Profiles.Any(p => p.Id == imported.Id))
        {
            imported.Id = Guid.NewGuid().ToString("N");
        }

        Profiles.Add(imported);
        SaveProfileImmediate(imported);
        SwitchProfile(imported);
        SelectedProfile = imported;
        OnPropertyChanged(nameof(SelectedProfile));
        RaiseTrayState();
        ShowToast($"Imported profile '{imported.Name}'.", ToastKind.Success);
        AppendLog("info", $"imported profile · {imported.Name}");
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "profile" : cleaned;
    }

    private EngineStatus SafeStatus()
    {
        try
        {
            return _engine.Status ?? EngineStatus.Idle;
        }
        catch
        {
            return EngineStatus.Idle;
        }
    }

    private EngineStatus? SafeLiveStatus()
    {
        try
        {
            return _engine.Status;
        }
        catch
        {
            return null;
        }
    }

    public static ValidationResult? SafeClickerValidation(ClickerConfig config)
    {
        try
        {
            return ClickerConfigValidator.Validate(config);
        }
        catch
        {
            return null;
        }
    }

    public static ValidationResult? SafeMacroValidation(MacroDefinition macro)
    {
        try
        {
            return MacroValidator.Validate(macro);
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------
    // Global hotkeys
    // ------------------------------------------------------------------

    public HotkeySlotViewModel CreateGlobalSlot(string title, string description, GlobalHotkeyKind kind, bool allowClear = true) =>
        new(title, description, allowClear,
            () => kind == GlobalHotkeyKind.ProfileSwitch
                ? _settings.ProfileSwitchHotkey
                : GetGlobalHotkey(_activeProfile, kind),
            candidate => TrySetGlobalHotkey(kind, candidate));

    public string? TrySetGlobalHotkey(GlobalHotkeyKind kind, HotkeyBinding? candidate)
    {
        if (kind == GlobalHotkeyKind.EmergencyStop && candidate is null)
        {
            return "Emergency Stop can't be cleared.";
        }

        if (kind == GlobalHotkeyKind.ProfileSwitch)
        {
            ValidationResult appResult;
            try
            {
                appResult = ProfileValidator.ValidateHotkeys(_activeProfile, candidate);
            }
            catch (Exception ex)
            {
                return "Couldn't validate the hotkey: " + ex.Message;
            }

            if (!appResult.IsValid)
            {
                return MacroViewModel.FormatHotkeyValidationError(appResult.ErrorSummary);
            }

            _settings.ProfileSwitchHotkey = candidate;
            SaveSettingsNow();
            OnGlobalHotkeysChanged();
            return null;
        }

        var clone = _activeProfile.Clone();
        SetGlobalHotkey(clone, kind, candidate);

        ValidationResult result;
        try
        {
            result = ProfileValidator.ValidateHotkeys(clone, _settings.ProfileSwitchHotkey);
        }
        catch (Exception ex)
        {
            return "Couldn't validate the hotkey: " + ex.Message;
        }

        if (!result.IsValid)
        {
            return MacroViewModel.FormatHotkeyValidationError(result.ErrorSummary);
        }

        SetGlobalHotkey(_activeProfile, kind, candidate);
        OnGlobalHotkeysChanged();
        return null;
    }

    /// <summary>Called after global hotkeys changed (capture or reset) to sync engine, saves, and UI.</summary>
    public void NotifyGlobalHotkeysChanged() => OnGlobalHotkeysChanged();

    private void OnGlobalHotkeysChanged()
    {
        ConfigureEngine();
        MarkDirty();
        Clicker.RefreshHotkeys();
        Macro.RefreshTriggerDisplays();
        OnPropertyChanged(nameof(TriggerHint));
        OnPropertyChanged(nameof(StatusPillText));
        OnPropertyChanged(nameof(PrimaryHotkeyText));
        OnPropertyChanged(nameof(CaptureHotkeyText));
        OnPropertyChanged(nameof(RecordHotkeyText));
        OnPropertyChanged(nameof(StopMacroHotkeyText));
        OnPropertyChanged(nameof(PauseResumeHotkeyText));
        OnPropertyChanged(nameof(ProfileSwitchHotkeyText));
        OnPropertyChanged(nameof(EmergencyHotkeyText));
        Preferences.RefreshSlots();
    }

    public static HotkeyBinding? GetGlobalHotkey(AppProfile profile, GlobalHotkeyKind kind) => kind switch
    {
        GlobalHotkeyKind.StartStopClicker => profile.StartStopClickerHotkey,
        GlobalHotkeyKind.CapturePoint => profile.CapturePointHotkey,
        GlobalHotkeyKind.Record => profile.RecordHotkey,
        GlobalHotkeyKind.StopMacro => profile.StopMacroHotkey,
        GlobalHotkeyKind.PauseResume => profile.PauseResumeHotkey,
        GlobalHotkeyKind.EmergencyStop => profile.EmergencyStopHotkey,
        _ => null,
    };

    public static void SetGlobalHotkey(AppProfile profile, GlobalHotkeyKind kind, HotkeyBinding? binding)
    {
        switch (kind)
        {
            case GlobalHotkeyKind.StartStopClicker:
                profile.StartStopClickerHotkey = binding;
                break;
            case GlobalHotkeyKind.CapturePoint:
                profile.CapturePointHotkey = binding;
                break;
            case GlobalHotkeyKind.Record:
                profile.RecordHotkey = binding;
                break;
            case GlobalHotkeyKind.StopMacro:
                profile.StopMacroHotkey = binding;
                break;
            case GlobalHotkeyKind.PauseResume:
                profile.PauseResumeHotkey = binding;
                break;
            case GlobalHotkeyKind.EmergencyStop:
                profile.EmergencyStopHotkey = binding;
                break;
        }
    }

    // ------------------------------------------------------------------
    // Profiles
    // ------------------------------------------------------------------

    private void SwitchProfile(AppProfile target)
    {
        if (ReferenceEquals(target, _activeProfile))
        {
            return;
        }

        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before switching profiles.", ToastKind.Warning);
            return;
        }

        FlushSave();

        try
        {
            _engine.StopAll();
        }
        catch
        {
            // Switching profiles should still work even if the engine is mid-shutdown.
        }

        ActivateProfileInternal(target, saveSettings: true, configure: true);
    }

    private void ActivateProfileInternal(AppProfile profile, bool saveSettings, bool configure)
    {
        _saveTimer.Stop();
        _dirty = false;
        _dirtyMacros.Clear();

        _activeProfile = profile;
        _settings.ActiveProfileId = profile.Id;

        Clicker = new ClickerViewModel(this, profile);
        Macro = new MacroViewModel(this, profile);
        Preferences = new SettingsViewModel(this, profile);

        Clicker.OnStatusChanged(_status);
        Macro.OnStatusChanged(_status);

        OnPropertyChanged(nameof(SelectedProfile));
        OnPropertyChanged(nameof(ActiveProfile));
        OnPropertyChanged(nameof(CanRenameProfile));
        OnPropertyChanged(nameof(CanDeleteProfile));
        OnPropertyChanged(nameof(TriggerHint));
        OnPropertyChanged(nameof(ArmedToolText));
        OnPropertyChanged(nameof(PrimaryHotkeyText));
        OnPropertyChanged(nameof(CaptureHotkeyText));
        OnPropertyChanged(nameof(RecordHotkeyText));
        OnPropertyChanged(nameof(StopMacroHotkeyText));
        OnPropertyChanged(nameof(PauseResumeHotkeyText));
        OnPropertyChanged(nameof(ProfileSwitchHotkeyText));
        OnPropertyChanged(nameof(EmergencyHotkeyText));
        OnPropertyChanged(nameof(ContextProfileName));
        OnPropertyChanged(nameof(ContextHudOrMacro));
        OnPropertyChanged(nameof(HudProfileName));
        NotifySaveState();
        OnPropertyChanged(nameof(TrayTooltip));

        if (configure)
        {
            ConfigureEngine();
        }

        if (saveSettings)
        {
            SaveSettingsNow();
        }

        RaiseTrayState();
        RelayCommand.Requery();
        AppendLog("ready", BuildProfileReadyLog());
    }

    private void NewProfile()
    {
        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before changing profiles.", ToastKind.Warning);
            return;
        }

        PromptText(
            "New profile",
            "Profiles keep separate settings, macros, and hotkeys.",
            string.Empty,
            "Profile name",
            "Create",
            text =>
            {
                var name = text.Trim();
                if (name.Length == 0) return "Enter a profile name.";
                if (name.Length > 60) return "Keep the name to 60 characters or fewer.";
                if (Profiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return "A profile with that name already exists.";
                return null;
            },
            text => CreateProfile(text.Trim()));
    }

    private void CreateProfile(string name)
    {
        AppProfile profile;
        try
        {
            profile = ProfileFactory.CreateNew(name);
        }
        catch (Exception ex)
        {
            ShowToast("Couldn't create the profile: " + ex.Message, ToastKind.Error);
            return;
        }

        profile.IsBuiltIn = false;
        Profiles.Add(profile);
        SaveProfileImmediate(profile);
        SwitchProfile(profile);
        SelectedProfile = profile;
        OnPropertyChanged(nameof(SelectedProfile));
        ShowToast($"Profile '{profile.Name}' created.", ToastKind.Success);
    }

    private void DuplicateActiveProfile()
    {
        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before changing profiles.", ToastKind.Warning);
            return;
        }

        var source = _activeProfile;
        var copy = SafeCloneProfile(source);
        if (copy is null)
        {
            ShowToast("Couldn't duplicate this profile.", ToastKind.Error);
            return;
        }

        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = UniqueProfileName(source.Name + " copy");
        copy.IsBuiltIn = false;
        copy.UpdatedAt = DateTimeOffset.UtcNow;
        foreach (var macro in copy.Macros)
        {
            macro.Id = Guid.NewGuid().ToString("N");
            macro.UpdatedAt = DateTimeOffset.UtcNow;
        }

        Profiles.Add(copy);
        SaveProfileImmediate(copy);
        SwitchProfile(copy);
        SelectedProfile = copy;
        OnPropertyChanged(nameof(SelectedProfile));
        ShowToast($"Profile '{copy.Name}' created.", ToastKind.Success);
    }

    private void RenameActiveProfile()
    {
        var profile = _activeProfile;
        if (profile.IsBuiltIn)
        {
            return;
        }

        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before changing profiles.", ToastKind.Warning);
            return;
        }

        PromptText(
            "Rename profile",
            "Enter a new name.",
            profile.Name,
            "Profile name",
            "Rename",
            text =>
            {
                var name = text.Trim();
                if (name.Length == 0) return "Enter a profile name.";
                if (name.Length > 60) return "Keep the name to 60 characters or fewer.";
                if (Profiles.Any(p => !ReferenceEquals(p, profile) && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return "A profile with that name already exists.";
                return null;
            },
            text =>
            {
                var name = text.Trim();
                if (string.Equals(profile.Name, name, StringComparison.Ordinal))
                {
                    return;
                }

                profile.Name = name;
                MarkDirty();
                FlushSave();
                RefreshProfileList();
                NotifySaveState();
                OnPropertyChanged(nameof(TriggerHint));
                OnPropertyChanged(nameof(ContextProfileName));
                OnPropertyChanged(nameof(HudProfileName));
                ShowToast($"Profile renamed to '{name}'.", ToastKind.Success);
            });
    }

    private void DeleteActiveProfile()
    {
        var profile = _activeProfile;
        if (profile.IsBuiltIn)
        {
            return;
        }

        if (IsRecordingInProgress)
        {
            ShowToast("Stop recording before changing profiles.", ToastKind.Warning);
            return;
        }

        Confirm(
            "Delete profile?",
            $"Delete '{profile.Name}' and its macros and settings? This can't be undone.",
            "Delete",
            danger: true,
            onConfirm: () =>
            {
                var fallback = Profiles.FirstOrDefault(p => p.Id == ProfileFactory.DefaultProfileId && !ReferenceEquals(p, profile))
                    ?? Profiles.FirstOrDefault(p => !ReferenceEquals(p, profile));
                if (fallback is null)
                {
                    ShowToast("At least one profile is required.", ToastKind.Warning);
                    return;
                }

                try
                {
                    _engine.StopAll();
                }
                catch
                {
                    // Continue deleting even if the engine is already idle/broken.
                }

                _saveTimer.Stop();
                _dirty = false;
                _dirtyMacros.Clear();

                _syncingProfiles = true;
                Profiles.Remove(profile);
                _syncingProfiles = false;
                if (_persistenceEnabled && _store is not null)
                {
                    try
                    {
                        _store.DeleteProfile(profile.Id);
                    }
                    catch (Exception ex)
                    {
                        ShowToast("Profile removed, but its files couldn't be deleted: " + ex.Message, ToastKind.Warning);
                    }
                }

                ActivateProfileInternal(fallback, saveSettings: true, configure: true);
                ShowToast($"Profile '{profile.Name}' deleted.", ToastKind.Info);
            });
    }

    private void RefreshProfileList()
    {
        var active = _activeProfile;
        var ordered = Profiles.ToList();
        _syncingProfiles = true;
        Profiles.Clear();
        foreach (var profile in ordered)
        {
            Profiles.Add(profile);
        }

        _syncingProfiles = false;
        OnPropertyChanged(nameof(SelectedProfile));
    }

    private string UniqueProfileName(string baseName)
    {
        var name = baseName.Trim();
        if (name.Length > 60)
        {
            name = name[..60].TrimEnd();
        }

        var candidate = name;
        var index = 2;
        while (Profiles.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            var suffix = $" ({index++})";
            var trimmed = name.Length + suffix.Length > 60 ? name[..(60 - suffix.Length)].TrimEnd() : name;
            candidate = trimmed + suffix;
        }

        return candidate;
    }

    private AppProfile? SafeCloneProfile(AppProfile source)
    {
        try
        {
            return source.Clone();
        }
        catch
        {
            return null;
        }
    }

    private static AppProfile CreateFallbackProfile()
    {
        try
        {
            return ProfileFactory.CreateDefault();
        }
        catch
        {
            return new AppProfile { Id = ProfileFactory.DefaultProfileId, Name = "Default", IsBuiltIn = true };
        }
    }

    // ------------------------------------------------------------------
    // Idle hint helpers
    // ------------------------------------------------------------------

    private static string? FormatOrNull(HotkeyBinding? binding) => binding is null ? null : HotkeyDisplay.Format(binding);

    // ------------------------------------------------------------------
    // Shutdown
    // ------------------------------------------------------------------

    public void Dispose()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        _saveTimer.Stop();
        _statusTimer.Stop();
        _toastTimer.Stop();
        _recChromeTimer.Stop();

        _engine.StatusChanged -= OnEngineStatusChanged;
        _engine.ProfileSwitchRequested -= OnEngineProfileSwitchRequested;
        _engine.PointCaptured -= OnEnginePointCaptured;
        _engine.RecordingCompleted -= OnEngineRecordingCompleted;
        _engine.RecordingProgress -= OnEngineRecordingProgress;

        try
        {
            FlushSave();
        }
        catch
        {
            // Best-effort save on exit.
        }

        SaveSettingsNow();

        try
        {
            _engine.StopAll();
        }
        catch
        {
            // The engine may already be disposed.
        }

        try
        {
            _engine.Dispose();
        }
        catch
        {
            // Ignore disposal failures during shutdown.
        }
    }
}