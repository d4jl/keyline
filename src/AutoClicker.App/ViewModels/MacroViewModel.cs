using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AutoClicker.App.Services;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Core.Services;
using AutoClicker.Input;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace AutoClicker.App.ViewModels;

/// <summary>
/// Macro Explorer, Timeline 2.0 editor (drag reorder, duplicate, edit key/button, insert wait, playback speed,
/// pause/resume), Hold-to-Repeat properties, Inspector, recorder workflow, and playback.
/// </summary>
public sealed class MacroViewModel : ObservableObject
{
    private const double MaxActionDelayMs = 3_600_000;
    private const double MaxLoopGapMs = 3_600_000;
    private const double SpeedStep = 0.05;

    private readonly MainViewModel _main;
    private readonly AppProfile _profile;
    private readonly List<MacroItemViewModel> _items = new();
    private readonly MacroEditHistory _history = new();
    private readonly HashSet<MacroActionViewModel> _selectedActions = new();
    private readonly List<MacroAction> _actionClipboard = new();
    private EngineStatus _status;

    // Live recording draft (in memory only until RecordingCompleted finalises it).
    private MacroDefinition? _recordingDraft;
    private double _recordingElapsedMs;
    private int _recordingRawEvents;

    private MacroItemViewModel? _selectedMacro;
    private MacroActionViewModel? _selectedAction;
    private MacroActionViewModel? _selectionAnchor;
    private MacroActionViewModel? _capturingAction;
    private bool _suppressSelection;
    private string _searchText = string.Empty;

    private string _nameText = string.Empty;
    private string? _nameError;
    private string _descriptionText = string.Empty;
    private string? _descriptionError;
    private string _repeatCountText = "1";
    private string? _repeatCountError;
    private string _loopGapText = "0";
    private string? _loopGapError;
    private string _playbackSpeedText = "1";
    private string? _playbackSpeedError;
    private string _holdIntervalText = "100";
    private string? _holdIntervalError;
    private string _holdHoldText = "40";
    private string? _holdHoldError;
    private bool _holdKeyIsCapturingKey;

    public MacroViewModel(MainViewModel main, AppProfile profile)
    {
        _main = main;
        _profile = profile;
        _status = main.Status;

        FilteredMacros = new ObservableCollection<MacroItemViewModel>();
        Actions = new ObservableCollection<MacroActionViewModel>();

        NewMacroCommand = new RelayCommand(NewMacro, () => !IsRecordingDraftLocked);
        NewHoldKeyMacroCommand = new RelayCommand(NewHoldKeyMacro, () => !IsRecordingDraftLocked);
        AddTriggerCommand = new RelayCommand(AddTrigger, () => HasSelectedMacro && CanEditSelected);
        InsertActionCommand = new RelayCommand(InsertActionFromParameter, _ => InsertWaitEnabled);
        ImportMacroCommand = new RelayCommand(ImportMacro, () => !IsRecordingDraftLocked);
        ExportMacroCommand = new RelayCommand(ExportMacro, () => HasSelectedMacro && !IsRecordingDraftLocked);
        DuplicateMacroCommand = new RelayCommand(DuplicateMacro, () => HasSelectedMacro && !IsRecordingDraftLocked);
        DeleteMacroCommand = new RelayCommand(DeleteMacro, () => HasSelectedMacro && !IsRecordingDraftLocked);
        InsertWaitCommand = new RelayCommand(InsertWait, () => InsertWaitEnabled);
        ToggleRecordCommand = new RelayCommand(() => _main.ToggleRecordingFromUi());
        TogglePlayCommand = new RelayCommand(TogglePlay);
        TogglePauseCommand = new RelayCommand(() => _main.ToggleMacroPauseFromUi(), () => PauseButtonEnabled);
        SpeedDownCommand = new RelayCommand(() => StepSpeed(-SpeedStep), () => CanEditSelected && IsRecordedSelected);
        SpeedUpCommand = new RelayCommand(() => StepSpeed(SpeedStep), () => CanEditSelected && IsRecordedSelected);
        SetSpeedCommand = new RelayCommand(SetSpeedFromParameter, _ => CanEditSelected && IsRecordedSelected);
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);

        UndoCommand = new RelayCommand(Undo, () => CanUndo);
        RedoCommand = new RelayCommand(Redo, () => CanRedo);
        CopyActionsCommand = new RelayCommand(CopySelectedActions, () => CanCopySelection);
        PasteActionsCommand = new RelayCommand(() => PasteActions(), () => CanPasteActions);
        DuplicateSelectedActionsCommand = new RelayCommand(() => DuplicateSelectedActions(), () => CanEditSelection);
        DeleteSelectedActionsCommand = new RelayCommand(() => DeleteSelectedActions(), () => CanEditSelection);
        MoveSelectionUpCommand = new RelayCommand(() => MoveSelectedActions(-1), () => CanMoveSelectionUp);
        MoveSelectionDownCommand = new RelayCommand(() => MoveSelectedActions(1), () => CanMoveSelectionDown);
        UndoLastRecordedActionCommand = new RelayCommand(UndoLastRecordedAction, () => CanUndoLastRecordedAction);

        RebuildLibrary(main.Settings.LastSelectedMacroId);
        UpdateActiveFlags();
    }

    public ObservableCollection<MacroItemViewModel> FilteredMacros { get; }

    public ObservableCollection<MacroActionViewModel> Actions { get; }

    public RelayCommand NewMacroCommand { get; }

    public RelayCommand NewHoldKeyMacroCommand { get; }

    public RelayCommand AddTriggerCommand { get; }

    public RelayCommand InsertActionCommand { get; }

    public RelayCommand ImportMacroCommand { get; }

    public RelayCommand ExportMacroCommand { get; }

    public RelayCommand DuplicateMacroCommand { get; }

    public RelayCommand DeleteMacroCommand { get; }

    public RelayCommand InsertWaitCommand { get; }

    public RelayCommand ToggleRecordCommand { get; }

    public RelayCommand TogglePlayCommand { get; }

    public RelayCommand TogglePauseCommand { get; }

    public RelayCommand SpeedDownCommand { get; }

    public RelayCommand SpeedUpCommand { get; }

    public RelayCommand SetSpeedCommand { get; }

    public RelayCommand ClearSearchCommand { get; }

    // Undo / Redo (timeline editor history for the selected macro)
    public RelayCommand UndoCommand { get; }

    public RelayCommand RedoCommand { get; }

    // Multi-selection bulk actions
    public RelayCommand CopyActionsCommand { get; }

    public RelayCommand PasteActionsCommand { get; }

    public RelayCommand DuplicateSelectedActionsCommand { get; }

    public RelayCommand DeleteSelectedActionsCommand { get; }

    public RelayCommand MoveSelectionUpCommand { get; }

    public RelayCommand MoveSelectionDownCommand { get; }

    // Recording banner "Undo last"
    public RelayCommand UndoLastRecordedActionCommand { get; }

    // ------------------------------------------------------------------
    // Explorer / library
    // ------------------------------------------------------------------

    public string SearchText
    {
        get => _searchText;
        set
        {
            var next = value ?? string.Empty;
            if (IsRecordingCountdown && !string.Equals(_searchText, next, StringComparison.Ordinal))
            {
                // The library is locked during the pre-roll countdown; keep the search box in sync with the frozen filter.
                OnPropertyChanged();
                return;
            }

            if (Set(ref _searchText, next))
            {
                OnPropertyChanged(nameof(HasSearch));
                ApplyFilter(null);
            }
        }
    }

    public bool HasSearch => !string.IsNullOrWhiteSpace(_searchText);

    public string MacroCountText => _items.Count.ToString(CultureInfo.CurrentCulture);

    public bool IsLibraryEmpty => FilteredMacros.Count == 0 && !HasSearch;

    public bool IsSearchEmpty => FilteredMacros.Count == 0 && HasSearch;

    public bool HasLibraryItems => FilteredMacros.Count > 0;

    public MacroItemViewModel? SelectedMacro
    {
        get => _selectedMacro;
        set
        {
            if (_suppressSelection)
            {
                // The selector pushed null while we were rebuilding the list; keep the real selection.
                OnPropertyChanged();
                return;
            }

            if (ReferenceEquals(_selectedMacro, value))
            {
                return;
            }

            // While a recording draft exists it stays selected so its live timeline and REC state remain visible.
            if (_recordingDraft is not null && !ReferenceEquals(value?.Macro, _recordingDraft))
            {
                OnPropertyChanged();
                return;
            }

            // The pre-roll countdown also locks the library and the selection.
            if (IsRecordingCountdown && !ReferenceEquals(_selectedMacro, value))
            {
                OnPropertyChanged();
                return;
            }

            EndKeyCapture();
            ClearEditHistory();
            _selectedMacro = value;
            if (value is not null && !ReferenceEquals(value.Macro, _recordingDraft))
            {
                _main.Settings.LastSelectedMacroId = value.Macro.Id;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedMacro));
            OnPropertyChanged(nameof(HasNoSelectedMacro));
            _main.SaveSettingsNow();
            ReloadSelected();
        }
    }

    /// <summary>Selects a macro by id (clearing the search filter if needed). Returns false when it no longer exists.</summary>
    public bool SelectMacroById(string macroId)
    {
        if (string.IsNullOrEmpty(macroId))
        {
            return false;
        }

        var exists = _items.Any(i => string.Equals(i.Macro.Id, macroId, StringComparison.Ordinal))
            || _profile.Macros.Any(m => string.Equals(m.Id, macroId, StringComparison.Ordinal));
        if (!exists)
        {
            return false;
        }

        // A live recording draft cannot be deselected; keep the draft selected.
        if (_recordingDraft is not null)
        {
            return true;
        }

        // Pre-roll countdown locks the library until it finishes or is cancelled.
        if (IsRecordingCountdown)
        {
            return false;
        }

        if (FilteredMacros.Any(i => i.Macro.Id == macroId))
        {
            var item = FilteredMacros.First(i => i.Macro.Id == macroId);
            if (!ReferenceEquals(_selectedMacro, item))
            {
                SelectedMacro = item;
            }

            return true;
        }

        ResetSearchSilently();
        RebuildLibrary(macroId);
        return true;
    }

    public bool HasSelectedMacro => _selectedMacro is not null;

    public bool HasNoSelectedMacro => _selectedMacro is null;

    private void ResetSearchSilently()
    {
        if (_searchText.Length == 0)
        {
            return;
        }

        _searchText = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(HasSearch));
    }

    private void RebuildLibrary(string? selectId)
    {
        var targetId = selectId ?? _selectedMacro?.Macro.Id ?? _main.Settings.LastSelectedMacroId;
        ClearEditHistory();

        _items.Clear();
        foreach (var macro in _profile.Macros)
        {
            _items.Add(new MacroItemViewModel(this, macro));
        }

        OnPropertyChanged(nameof(MacroCountText));
        ApplyFilter(targetId);
        UpdateActiveFlags();
    }

    private void ApplyFilter(string? selectId)
    {
        var targetId = selectId ?? _selectedMacro?.Macro.Id;
        var query = _searchText.Trim();

        _suppressSelection = true;
        try
        {
            FilteredMacros.Clear();
            foreach (var item in _items)
            {
                if (Matches(item, query))
                {
                    FilteredMacros.Add(item);
                }
            }
        }
        finally
        {
            _suppressSelection = false;
        }

        MacroItemViewModel? target = null;
        if (!string.IsNullOrEmpty(targetId))
        {
            target = FilteredMacros.FirstOrDefault(i => i.Macro.Id == targetId);
        }

        // The recording draft always owns the selection while it exists.
        if (_recordingDraft is not null)
        {
            target = FilteredMacros.FirstOrDefault(i => ReferenceEquals(i.Macro, _recordingDraft)) ?? target;
        }

        target ??= FilteredMacros.FirstOrDefault();

        if (!ReferenceEquals(_selectedMacro, target))
        {
            EndKeyCapture();
            ClearEditHistory();
            _selectedMacro = target;
            // Never remember the transient recording draft as the last selected macro.
            if (target is not null && !ReferenceEquals(target.Macro, _recordingDraft))
            {
                _main.Settings.LastSelectedMacroId = target.Macro.Id;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedMacro));
            OnPropertyChanged(nameof(HasNoSelectedMacro));
            ReloadSelected();
        }
        else
        {
            OnPropertyChanged();
        }

        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(IsSearchEmpty));
        OnPropertyChanged(nameof(HasLibraryItems));
    }

    private bool Matches(MacroItemViewModel item, string query)
    {
        if (query.Length == 0 || item.IsRecordingDraft || item.Macro == _recordingDraft)
        {
            return true;
        }

        return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.TypeText.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (item.Macro.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    // ------------------------------------------------------------------
    // Selected macro: general
    // ------------------------------------------------------------------

    public bool IsRecordedSelected => _selectedMacro?.Macro.Type == MacroType.Recorded;

    public bool IsHoldSelected => _selectedMacro?.Macro.Type == MacroType.HoldToRepeat;

    public bool IsHoldKeySelected => _selectedMacro?.Macro.Type == MacroType.HoldKey;

    public bool ShowHoldProperties => IsHoldSelected || IsHoldKeySelected;

    public string SelectedTypeText => _selectedMacro?.TypeText ?? string.Empty;

    public SymbolRegular SelectedGlyph => _selectedMacro?.Glyph ?? SymbolRegular.Code24;

    public string BreadcrumbText => _selectedMacro?.Macro.Name ?? string.Empty;

    public string InspectorMetaText
    {
        get
        {
            if (_selectedMacro is null)
            {
                return string.Empty;
            }

            var macro = _selectedMacro.Macro;
            if (macro.Type == MacroType.HoldToRepeat)
            {
                return $"Hold-to-Repeat · every {MacroFormatting.FormatInterval(macro.HoldToRepeat?.IntervalMs ?? 100)}";
            }

            if (macro.Type == MacroType.HoldKey)
            {
                return "Hold Key";
            }

            var speed = SafeSpeed(macro.PlaybackSpeed);
            var pass = macro.Actions.Sum(a => a.ExecutionDurationMs) / speed;
            return $"Recorded · {MacroFormatting.FormatDuration(pass)}";
        }
    }

    public HotkeySlotViewModel? TriggerSlot => _selectedMacro?.TriggerSlot;

    public ObservableCollection<MacroTriggerSlotViewModel>? TriggerSlots => _selectedMacro?.TriggerSlots;

    public bool HasTriggerSlots => TriggerSlots is { Count: > 0 };

    /// <summary>Formatted primary action hotkey (the tab-scoped StartStopClicker binding), or "Not set".</summary>
    public string PrimaryHotkeyText => _profile.StartStopClickerHotkey is null
        ? "Not set"
        : HotkeyDisplay.Format(_profile.StartStopClickerHotkey);

    public bool PrimaryHotkeyBound => _profile.StartStopClickerHotkey is not null;

    public string StopHotkeyText => HotkeyDisplay.Format(_profile.StopMacroHotkey);

    public bool StopHotkeyBound => _profile.StopMacroHotkey is not null;

    public string TriggerDescription
    {
        get
        {
            var macro = _selectedMacro?.Macro;
            if (macro is null)
            {
                return string.Empty;
            }

            if (macro.Type == MacroType.HoldToRepeat)
            {
                return "Hold to repeat the target.";
            }

            if (macro.Type == MacroType.HoldKey)
            {
                return "Hold to press and hold the target.";
            }

            return macro.HoldToRun
                ? "Hold to run; releasing finishes the pass."
                : "Tap to play or stop.";
        }
    }

    /// <summary>Helper text under the inspector trigger field explaining global macro triggers and the primary hotkey.</summary>
    public string TriggerHelpText =>
        "Per-macro triggers work from any tab; they can't reuse a global or primary hotkey.";

    public string PlayButtonToolTip => _selectedMacro?.Macro.HoldToRun == true
        ? "Play or stop using the Playback setting. Hold the trigger or primary hotkey to run repeatedly."
        : "Play or stop using the Playback setting.";

    // ------------------------------------------------------------------
    // Selected macro: name + description
    // ------------------------------------------------------------------

    public string MacroName
    {
        get => _nameText;
        set
        {
            var next = value ?? string.Empty;
            if (_nameText == next)
            {
                return;
            }

            _nameText = next;
            OnPropertyChanged();

            if (_selectedMacro is null)
            {
                return;
            }

            var trimmed = next.Trim();
            string? error = null;
            if (trimmed.Length == 0)
            {
                error = "Enter a macro name.";
            }
            else if (trimmed.Length > MacroLimits.MaxNameLength)
            {
                error = $"Keep the name to {MacroLimits.MaxNameLength} characters or fewer.";
            }

            _nameError = error;
            OnPropertyChanged(nameof(MacroNameError));
            OnPropertyChanged(nameof(HasMacroNameError));

            if (error is null && !string.Equals(_selectedMacro.Macro.Name, trimmed, StringComparison.Ordinal))
            {
                PushUndoSnapshot("name");
                _selectedMacro.Macro.Name = trimmed;
                OnMacroEdited(_selectedMacro, structural: false);
            }
            else
            {
                RaisePlayComputed();
            }
        }
    }

    public string? MacroNameError => _nameError;

    public bool HasMacroNameError => !string.IsNullOrEmpty(_nameError);

    public string MacroDescription
    {
        get => _descriptionText;
        set
        {
            var next = value ?? string.Empty;
            if (_descriptionText == next)
            {
                return;
            }

            _descriptionText = next;
            OnPropertyChanged();

            if (_selectedMacro is null)
            {
                return;
            }

            var trimmed = next.Trim();
            string? error = null;
            if (trimmed.Length > 300)
            {
                error = "Keep the description to 300 characters or fewer.";
            }

            _descriptionError = error;
            OnPropertyChanged(nameof(MacroDescriptionError));
            OnPropertyChanged(nameof(HasMacroDescriptionError));

            if (error is null && !string.Equals(_selectedMacro.Macro.Description ?? string.Empty, trimmed, StringComparison.Ordinal))
            {
                PushUndoSnapshot("description");
                _selectedMacro.Macro.Description = trimmed;
                OnMacroEdited(_selectedMacro, structural: false);
            }
        }
    }

    public string? MacroDescriptionError => _descriptionError;

    public bool HasMacroDescriptionError => !string.IsNullOrEmpty(_descriptionError);

    // ------------------------------------------------------------------
    // Selected macro: playback mode, speed, loop gap
    // ------------------------------------------------------------------

    public bool IsPlaybackOnce
    {
        get => _selectedMacro?.Macro.PlaybackMode == MacroPlaybackMode.Once;
        set { if (value) SetPlaybackMode(MacroPlaybackMode.Once); }
    }

    public bool IsPlaybackRepeat
    {
        get => _selectedMacro?.Macro.PlaybackMode == MacroPlaybackMode.RepeatCount;
        set { if (value) SetPlaybackMode(MacroPlaybackMode.RepeatCount); }
    }

    public bool IsPlaybackLoop
    {
        get => _selectedMacro?.Macro.PlaybackMode == MacroPlaybackMode.LoopUntilStopped;
        set { if (value) SetPlaybackMode(MacroPlaybackMode.LoopUntilStopped); }
    }

    private void SetPlaybackMode(MacroPlaybackMode mode)
    {
        if (_selectedMacro is null || _selectedMacro.Macro.PlaybackMode == mode)
        {
            return;
        }

        PushUndoSnapshot();
        _selectedMacro.Macro.PlaybackMode = mode;
        OnPropertyChanged(nameof(IsPlaybackOnce));
        OnPropertyChanged(nameof(IsPlaybackRepeat));
        OnPropertyChanged(nameof(IsPlaybackLoop));
        OnPropertyChanged(nameof(ShowLoopGap));
        OnMacroEdited(_selectedMacro, structural: false);
    }

    /// <summary>Loop gap is shown for Repeat and Loop modes (hidden for Once).</summary>
    public bool ShowLoopGap => IsRecordedSelected && _selectedMacro?.Macro.PlaybackMode != MacroPlaybackMode.Once;

    // Recorded macros only: trigger activates on tap (PlaybackMode) or repeats while held.
    public bool IsTapToRun
    {
        get => _selectedMacro?.Macro.HoldToRun == false;
        set { if (value) SetHoldToRun(false); }
    }

    public bool IsHoldToRun
    {
        get => _selectedMacro?.Macro.HoldToRun == true;
        set { if (value) SetHoldToRun(true); }
    }

    public string HoldToRunCaption => IsHoldToRun
        ? "Releasing finishes the current pass."
        : string.Empty;

    private void SetHoldToRun(bool holdToRun)
    {
        var item = _selectedMacro;
        if (item is null || item.Macro.Type != MacroType.Recorded || !CanEditSelected)
        {
            OnPropertyChanged(nameof(IsTapToRun));
            OnPropertyChanged(nameof(IsHoldToRun));
            return;
        }

        if (item.Macro.HoldToRun == holdToRun)
        {
            return;
        }

        PushUndoSnapshot();
        item.Macro.HoldToRun = holdToRun;
        OnPropertyChanged(nameof(IsTapToRun));
        OnPropertyChanged(nameof(IsHoldToRun));
        OnPropertyChanged(nameof(HoldToRunCaption));
        OnMacroEdited(item, structural: false);
    }

    public string RepeatCountText
    {
        get => _repeatCountText;
        set
        {
            if (!Set(ref _repeatCountText, value ?? string.Empty))
            {
                return;
            }

            if (_selectedMacro is null)
            {
                return;
            }

            if (int.TryParse(_repeatCountText.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var count)
                && count is >= 1 and <= 1_000_000)
            {
                _repeatCountError = null;
                if (_selectedMacro.Macro.RepeatCount != count)
                {
                    PushUndoSnapshot("repeat-count");
                    _selectedMacro.Macro.RepeatCount = count;
                    OnMacroEdited(_selectedMacro, structural: false);
                }
            }
            else
            {
                _repeatCountError = "Enter a whole number from 1 to 1,000,000.";
            }

            OnPropertyChanged(nameof(RepeatCountError));
            OnPropertyChanged(nameof(HasRepeatCountError));
            RaisePlayComputed();
        }
    }

    public string? RepeatCountError => _repeatCountError;

    public bool HasRepeatCountError => !string.IsNullOrEmpty(_repeatCountError);

    public string LoopGapText
    {
        get => _loopGapText;
        set
        {
            if (!Set(ref _loopGapText, value ?? string.Empty))
            {
                return;
            }

            if (_selectedMacro is null)
            {
                return;
            }

            if (TryParseDouble(_loopGapText, out var gap) && gap >= 0 && gap <= MaxLoopGapMs)
            {
                _loopGapError = null;
                if (Math.Abs(_selectedMacro.Macro.LoopGapMs - gap) > 0.0001)
                {
                    PushUndoSnapshot("loop-gap");
                    _selectedMacro.Macro.LoopGapMs = gap;
                    OnMacroEdited(_selectedMacro, structural: false);
                }
            }
            else
            {
                _loopGapError = $"Enter 0–{MaxLoopGapMs:N0} ms.";
            }

            OnPropertyChanged(nameof(LoopGapError));
            OnPropertyChanged(nameof(HasLoopGapError));
            RaisePlayComputed();
        }
    }

    public string? LoopGapError => _loopGapError;

    public bool HasLoopGapError => !string.IsNullOrEmpty(_loopGapError);

    public string PlaybackSpeedText
    {
        get => _playbackSpeedText;
        set
        {
            if (!Set(ref _playbackSpeedText, value ?? string.Empty))
            {
                return;
            }

            if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.Recorded)
            {
                return;
            }

            if (TryParseDouble(_playbackSpeedText, out var speed) && speed >= MacroSpeedLimits.Min && speed <= MacroSpeedLimits.Max)
            {
                _playbackSpeedError = null;
                var normalized = Math.Round(speed, 3);
                if (Math.Abs(_selectedMacro.Macro.PlaybackSpeed - normalized) > 0.0001)
                {
                    PushUndoSnapshot("playback-speed");
                    _selectedMacro.Macro.PlaybackSpeed = normalized;
                    OnMacroEdited(_selectedMacro, structural: false);
                }
            }
            else
            {
                _playbackSpeedError = "Enter a speed from 0.5× to 2.0×.";
            }

            OnPropertyChanged(nameof(PlaybackSpeedError));
            OnPropertyChanged(nameof(HasPlaybackSpeedError));
            RaisePlayComputed();
        }
    }

    public string? PlaybackSpeedError => _playbackSpeedError;

    public bool HasPlaybackSpeedError => !string.IsNullOrEmpty(_playbackSpeedError);

    private void StepSpeed(double delta)
    {
        if (_selectedMacro is null || !CanEditSelected || _selectedMacro.Macro.Type != MacroType.Recorded)
        {
            return;
        }

        var current = SafeSpeed(_selectedMacro.Macro.PlaybackSpeed);
        var next = Math.Round(Math.Clamp(current + delta, MacroSpeedLimits.Min, MacroSpeedLimits.Max), 2);
        ApplySpeed(next);
    }

    private void SetSpeedFromParameter(object? parameter)
    {
        if (_selectedMacro is null || !CanEditSelected || _selectedMacro.Macro.Type != MacroType.Recorded)
        {
            return;
        }

        if (parameter is string text && TryParseDouble(text, out var value))
        {
            ApplySpeed(Math.Clamp(value, MacroSpeedLimits.Min, MacroSpeedLimits.Max));
        }
    }

    private void ApplySpeed(double speed)
    {
        var item = _selectedMacro;
        if (item is null)
        {
            return;
        }

        var normalized = Math.Clamp(Math.Round(speed, 2), MacroSpeedLimits.Min, MacroSpeedLimits.Max);
        _playbackSpeedError = null;
        _playbackSpeedText = normalized.ToString("0.##", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(PlaybackSpeedText));
        OnPropertyChanged(nameof(PlaybackSpeedError));
        OnPropertyChanged(nameof(HasPlaybackSpeedError));
        if (Math.Abs(item.Macro.PlaybackSpeed - normalized) > 0.0001)
        {
            PushUndoSnapshot();
            item.Macro.PlaybackSpeed = normalized;
            OnMacroEdited(item, structural: false);
        }
        else
        {
            RaiseSelectedComputed();
        }
    }

    public string DurationSummary
    {
        get
        {
            if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.Recorded)
            {
                return string.Empty;
            }

            var macro = _selectedMacro.Macro;
            if (macro.Actions.Count == 0)
            {
                return string.Empty;
            }

            var speed = SafeSpeed(macro.PlaybackSpeed);
            var effective = macro.IterationDurationMs / speed;
            var one = MacroFormatting.FormatDuration(effective);
            var speedSuffix = Math.Abs(speed - 1.0) > 0.001 ? $" at {speed:0.##}×" : string.Empty;
            if (macro.HoldToRun)
            {
                return $"Hold to run · {one} per pass{speedSuffix}";
            }

            return macro.PlaybackMode switch
            {
                MacroPlaybackMode.Once => $"{one}{speedSuffix}",
                MacroPlaybackMode.RepeatCount =>
                    $"{Math.Max(1, macro.RepeatCount)}× · {MacroFormatting.FormatDuration(effective * Math.Max(1, macro.RepeatCount))} total{speedSuffix}",
                MacroPlaybackMode.LoopUntilStopped => $"Loop · {one} per pass{speedSuffix}",
                _ => one,
            };
        }
    }

    public string? PlaybackError
    {
        get
        {
            if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.Recorded)
            {
                return null;
            }

            var macro = _selectedMacro.Macro;
            if (macro.Actions.Count == 0)
            {
                return "No actions yet.";
            }

            if (macro.PlaybackMode == MacroPlaybackMode.LoopUntilStopped && macro.IterationDurationMs <= 0)
            {
                return "Loop duration must be above 0 ms.";
            }

            return null;
        }
    }

    public bool HasPlaybackError => PlaybackError is not null;

    // ------------------------------------------------------------------
    // Timeline
    // ------------------------------------------------------------------

    /// <summary>
    /// Primary selected action (inline focus target and anchor for the inspector). The timeline also tracks a
    /// multi-row selection in <see cref="HasActionSelection"/>; this property is the ListBox's selected item.
    /// </summary>
    public MacroActionViewModel? SelectedAction
    {
        get => _selectedAction;
        set
        {
            if (_suppressSelection)
            {
                return;
            }

            if (ReferenceEquals(_selectedAction, value))
            {
                return;
            }

            // Selector / TextBox focus driven single selection.
            ApplySelectionState(
                value is null ? Array.Empty<MacroActionViewModel>() : new[] { value },
                value,
                value);
        }
    }

    public bool HasSelectedAction => _selectedAction is not null;

    /// <summary>True when one or more timeline actions are selected (primary + any additional rows).</summary>
    public bool HasActionSelection => _selectedActions.Count > 0;

    public bool HasMultiActionSelection => _selectedActions.Count > 1;

    public int SelectedActionCount => _selectedActions.Count;

    public string SelectionCountText => _selectedActions.Count == 1
        ? "1 selected"
        : $"{_selectedActions.Count} selected";

    /// <summary>Bulk-action strip under the toolbar is shown while a timeline selection exists (not during pre-roll/recording).</summary>
    public bool ShowSelectionStrip => IsRecordedSelected && _selectedActions.Count > 0 && !IsRecordingActive;

    public bool HasClipboardActions => _actionClipboard.Count > 0;

    public bool CanCopySelection => IsRecordedSelected && _selectedActions.Count > 0 && !IsRecordingActive;

    /// <summary>True when the selected rows can be structurally edited (duplicate, delete, move, paste target).</summary>
    public bool CanEditSelection => IsRecordedSelected && _selectedActions.Count > 0 && CanEditSelected && !IsRecordingSelected;

    public bool CanPasteActions => IsRecordedSelected && CanEditSelected && !IsRecordingSelected && _actionClipboard.Count > 0;

    public bool CanMoveSelectionUp => CanEditSelection && CanMoveSelection(-1);

    public bool CanMoveSelectionDown => CanEditSelection && CanMoveSelection(1);

    /// <summary>True when the action row is part of the current selection.</summary>
    public bool IsActionSelected(MacroActionViewModel action) => _selectedActions.Contains(action);

    public bool HasActions => Actions.Count > 0;

    /// <summary>Regular "No actions yet" empty state (not shown for the live recording draft).</summary>
    public bool TimelineEmpty => IsRecordedSelected && Actions.Count == 0 && !IsRecordingSelected;

    /// <summary>Live recording draft with no captured actions yet: shows the concise "first input" empty card.</summary>
    public bool IsRecordingEmpty => IsRecordingSelected && Actions.Count == 0;

    public string ActionCountText => Actions.Count == 1 ? "1 action" : $"{Actions.Count} actions";

    public string TimelineDurationText => MacroFormatting.FormatDuration(Actions.Sum(a => a.Action.ExecutionDurationMs));

    public bool InsertWaitEnabled => IsRecordedSelected && CanEditSelected && !IsRecordingSelected;

    public void InsertActionFromParameter(object? parameter)
    {
        if (parameter is not string kind)
        {
            return;
        }

        MacroAction action = kind switch
        {
            "key" => MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 0, 40),
            "keydown" => MacroAction.KeyDownAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF),
            "keyup" => MacroAction.KeyUpAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF),
            "mouse" => MacroAction.MousePressAction(MouseButtonKind.Left, 0, 40),
            "mousedown" => MacroAction.MouseDownAction(MouseButtonKind.Left),
            "mouseup" => MacroAction.MouseUpAction(MouseButtonKind.Left),
            _ => MacroAction.WaitAction(500),
        };
        InsertAction(action);
    }

    private void InsertAction(MacroAction action)
    {
        if (_selectedMacro is null || !IsRecordedSelected || !CanEditSelected || IsRecordingSelected)
        {
            return;
        }

        EndKeyCapture();
        var macro = _selectedMacro.Macro;
        var insertAt = _selectedAction is not null ? Actions.IndexOf(_selectedAction) + 1 : macro.Actions.Count;
        if (insertAt <= 0 || insertAt > macro.Actions.Count)
        {
            insertAt = macro.Actions.Count;
        }

        PushUndoSnapshot();
        macro.Actions.Insert(insertAt, action);
        var vm = new MacroActionViewModel(this, action, insertAt);
        _suppressSelection = true;
        try
        {
            Actions.Insert(insertAt, vm);
            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        ApplySelectionState(new[] { vm }, vm, vm);
        OnMacroEdited(_selectedMacro, structural: true);
    }

    // Timeline 2.0: key capture state
    public MacroActionViewModel? CapturingAction
    {
        get => _capturingAction;
        private set
        {
            if (Set(ref _capturingAction, value))
            {
                OnPropertyChanged(nameof(IsCapturingActionKey));
            }
        }
    }

    public bool IsCapturingActionKey => _capturingAction is not null;

    // ------------------------------------------------------------------
    // Hold-to-repeat properties
    // ------------------------------------------------------------------

    public string HoldTargetText
    {
        get
        {
            var cfg = _selectedMacro?.Macro.HoldToRepeat;
            return cfg is null ? "—" : HotkeyDisplay.FormatInputTarget(cfg.TargetKind, cfg.Code);
        }
    }

    public string HoldTemplateNote => "Template target is read-only.";

    public string HoldIntervalText
    {
        get => _holdIntervalText;
        set
        {
            if (!Set(ref _holdIntervalText, value ?? string.Empty))
            {
                return;
            }

            if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.HoldToRepeat)
            {
                return;
            }

            if (TryParseDouble(_holdIntervalText, out var interval) && interval is >= 2 and <= 3_600_000)
            {
                _holdIntervalError = null;
                var cfg = EnsureHoldConfig(_selectedMacro.Macro);
                if (Math.Abs(cfg.IntervalMs - interval) > 0.0001)
                {
                    PushUndoSnapshot("hold-interval");
                    cfg.IntervalMs = interval;
                    OnMacroEdited(_selectedMacro, structural: false);
                }
            }
            else
            {
                _holdIntervalError = "Enter 2–3,600,000 ms.";
            }

            OnPropertyChanged(nameof(HoldIntervalError));
            OnPropertyChanged(nameof(HasHoldIntervalError));
            OnPropertyChanged(nameof(HoldSummary));
            RaisePlayComputed();
        }
    }

    public string? HoldIntervalError => _holdIntervalError;

    public bool HasHoldIntervalError => !string.IsNullOrEmpty(_holdIntervalError);

    public string HoldHoldText
    {
        get => _holdHoldText;
        set
        {
            if (!Set(ref _holdHoldText, value ?? string.Empty))
            {
                return;
            }

            if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.HoldToRepeat)
            {
                return;
            }

            var cfg = EnsureHoldConfig(_selectedMacro.Macro);
            if (TryParseDouble(_holdHoldText, out var hold) && hold >= 1 && hold < cfg.IntervalMs && hold <= 60_000)
            {
                _holdHoldError = null;
                if (Math.Abs(cfg.HoldMs - hold) > 0.0001)
                {
                    PushUndoSnapshot("hold-hold");
                    cfg.HoldMs = hold;
                    OnMacroEdited(_selectedMacro, structural: false);
                }
            }
            else
            {
                _holdHoldError = cfg.IntervalMs > 2
                    ? $"Enter 1–{Math.Min(60_000, Math.Ceiling(cfg.IntervalMs) - 1):0} ms (shorter than the interval)."
                    : "Hold time must be shorter than the interval.";
            }

            OnPropertyChanged(nameof(HoldHoldError));
            OnPropertyChanged(nameof(HasHoldHoldError));
            OnPropertyChanged(nameof(HoldSummary));
            RaisePlayComputed();
        }
    }

    public string? HoldHoldError => _holdHoldError;

    public bool HasHoldHoldError => !string.IsNullOrEmpty(_holdHoldError);

    public string HoldSummary
    {
        get
        {
            var macro = _selectedMacro?.Macro;
            var cfg = macro?.HoldToRepeat;
            if (macro is null || cfg is null)
            {
                return string.Empty;
            }

            var target = HotkeyDisplay.FormatInputTarget(cfg.TargetKind, cfg.Code);
            var triggerBinding = macro.AllTriggers().FirstOrDefault();
            var interval = MacroFormatting.FormatInterval(cfg.IntervalMs);
            var hold = MacroFormatting.FormatInterval(cfg.HoldMs);
            return triggerBinding is null
                ? $"Repeats {target} every {interval} ({hold} hold). No trigger assigned."
                : $"Repeats {target} every {interval} ({hold} hold) while {HotkeyDisplay.Format(triggerBinding)} is held.";
        }
    }

    public string HoldTriggerHint
    {
        get
        {
            var macro = _selectedMacro?.Macro;
            if (macro is null || macro.Type != MacroType.HoldToRepeat)
            {
                return string.Empty;
            }

            var trigger = macro.AllTriggers().FirstOrDefault();
            if (trigger is null)
            {
                return "Assign a trigger to use by hotkey.";
            }

            return $"Hold {HotkeyDisplay.Format(trigger)} to repeat {HoldTargetText}.";
        }
    }

    public bool HoldTriggerMissing => !(_selectedMacro?.Macro.AllTriggers().Any() ?? false);

    // --- Hold Key (press and hold a key/button while trigger held) ---

    public string HoldKeyTargetText
    {
        get
        {
            var cfg = _selectedMacro?.Macro.HoldKey;
            return cfg is null ? "—" : HotkeyDisplay.FormatInputTarget(cfg.TargetKind, cfg.Code);
        }
    }

    public bool HoldKeyIsKey
    {
        get => _selectedMacro?.Macro.HoldKey?.TargetKind != InputTargetKind.MouseButton;
        set { if (value) SetHoldKeyTargetKind(InputTargetKind.Key); }
    }

    public bool HoldKeyIsMouse
    {
        get => _selectedMacro?.Macro.HoldKey?.TargetKind == InputTargetKind.MouseButton;
        set { if (value) SetHoldKeyTargetKind(InputTargetKind.MouseButton); }
    }

    private void SetHoldKeyTargetKind(InputTargetKind kind)
    {
        if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.HoldKey || !CanEditSelected)
        {
            return;
        }

        var cfg = EnsureHoldKeyConfig(_selectedMacro.Macro);
        if (cfg.TargetKind == kind)
        {
            return;
        }

        PushUndoSnapshot("holdkey-target-kind");
        cfg.TargetKind = kind;
        if (kind == InputTargetKind.Key)
        {
            cfg.Code = HotkeyDefaults.VkLShift;
            cfg.ScanCode = HotkeyDefaults.ScanLShift;
        }
        else
        {
            cfg.Code = (int)MouseButtonKind.Left;
            cfg.ScanCode = 0;
        }

        _holdKeyIsCapturingKey = false;
        OnMacroEdited(_selectedMacro, structural: false);
        RaiseHoldKeyComputed();
    }

    public bool IsCapturingHoldKey
    {
        get => _holdKeyIsCapturingKey;
        private set
        {
            if (Set(ref _holdKeyIsCapturingKey, value))
            {
                OnPropertyChanged(nameof(HoldKeyKeyFieldText));
            }
        }
    }

    public string HoldKeyKeyFieldText => IsCapturingHoldKey
        ? "Press a key…"
        : _selectedMacro?.Macro.HoldKey is { } cfg && cfg.TargetKind == InputTargetKind.Key
            ? HotkeyDisplay.FormatKey(cfg.Code)
            : string.Empty;

    public void BeginHoldKeyCapture()
    {
        if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.HoldKey || !CanEditSelected || !HoldKeyIsKey)
        {
            return;
        }

        EndKeyCapture();
        IsCapturingHoldKey = true;
    }

    public void CancelHoldKeyCapture() => IsCapturingHoldKey = false;

    public void ApplyHoldKeyCapturedKey(int virtualKey)
    {
        IsCapturingHoldKey = false;
        if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.HoldKey || !CanEditSelected || virtualKey <= 0)
        {
            return;
        }

        int scanCode;
        try
        {
            scanCode = HotkeyFormatter.GetScanCode(virtualKey);
        }
        catch
        {
            scanCode = 0;
        }

        var cfg = EnsureHoldKeyConfig(_selectedMacro.Macro);
        if (cfg.Code == virtualKey && cfg.ScanCode == scanCode && cfg.TargetKind == InputTargetKind.Key)
        {
            return;
        }

        PushUndoSnapshot("holdkey-key");
        cfg.TargetKind = InputTargetKind.Key;
        cfg.Code = virtualKey;
        cfg.ScanCode = scanCode;
        OnMacroEdited(_selectedMacro, structural: false);
        RaiseHoldKeyComputed();
    }

    public int HoldKeyMouseButtonIndex
    {
        get
        {
            var cfg = _selectedMacro?.Macro.HoldKey;
            if (cfg is null || cfg.TargetKind != InputTargetKind.MouseButton)
            {
                return 0;
            }

            return cfg.Code is >= 0 and <= (int)MouseButtonKind.X2 ? cfg.Code : 0;
        }
        set
        {
            if (_selectedMacro is null || _selectedMacro.Macro.Type != MacroType.HoldKey || !CanEditSelected)
            {
                return;
            }

            if (value < 0 || value > (int)MouseButtonKind.X2)
            {
                return;
            }

            var cfg = EnsureHoldKeyConfig(_selectedMacro.Macro);
            if (cfg.TargetKind == InputTargetKind.MouseButton && cfg.Code == value)
            {
                return;
            }

            PushUndoSnapshot("holdkey-mouse");
            cfg.TargetKind = InputTargetKind.MouseButton;
            cfg.Code = value;
            cfg.ScanCode = 0;
            OnMacroEdited(_selectedMacro, structural: false);
            RaiseHoldKeyComputed();
        }
    }

    public string HoldKeySummary
    {
        get
        {
            var macro = _selectedMacro?.Macro;
            if (macro is null || macro.Type != MacroType.HoldKey)
            {
                return string.Empty;
            }

            var target = HotkeyDisplay.FormatInputTarget(macro.HoldKey?.TargetKind ?? InputTargetKind.Key, macro.HoldKey?.Code ?? HotkeyDefaults.VkLShift);
            var trigger = macro.AllTriggers().FirstOrDefault();
            return trigger is null
                ? $"Holds {target} while its trigger is held. No trigger assigned."
                : $"Holds {target} while {HotkeyDisplay.Format(trigger)} is held.";
        }
    }

    public string HoldKeyTriggerHint
    {
        get
        {
            var macro = _selectedMacro?.Macro;
            if (macro is null || macro.Type != MacroType.HoldKey)
            {
                return string.Empty;
            }

            var trigger = macro.AllTriggers().FirstOrDefault();
            return trigger is null
                ? "Assign a trigger to use by hotkey."
                : $"Hold {HotkeyDisplay.Format(trigger)} to hold {HoldKeyTargetText}.";
        }
    }

    public bool HoldKeyTriggerMissing => !(_selectedMacro?.Macro.AllTriggers().Any() ?? false);

    private void RaiseHoldKeyComputed()
    {
        OnPropertyChanged(nameof(HoldKeyTargetText));
        OnPropertyChanged(nameof(HoldKeyIsKey));
        OnPropertyChanged(nameof(HoldKeyIsMouse));
        OnPropertyChanged(nameof(HoldKeyKeyFieldText));
        OnPropertyChanged(nameof(HoldKeyMouseButtonIndex));
        OnPropertyChanged(nameof(HoldKeySummary));
        OnPropertyChanged(nameof(HoldKeyTriggerHint));
        OnPropertyChanged(nameof(HoldKeyTriggerMissing));
        OnPropertyChanged(nameof(InspectorMetaText));
    }

    // ------------------------------------------------------------------
    // Playback / recording state
    // ------------------------------------------------------------------

    public bool IsSelectedPlaying => _selectedMacro?.IsPlaying ?? false;

    public bool IsPaused => _status.Activity == EngineActivity.RunningMacro && _status.IsPaused;

    public string PlayButtonText => IsSelectedPlaying ? "Stop" : "Play";

    public SymbolRegular PlayButtonGlyph => IsSelectedPlaying ? SymbolRegular.Stop20 : SymbolRegular.Play20;

    public string PauseButtonText => IsPaused ? "Resume" : "Pause";

    public SymbolRegular PauseButtonGlyph => IsPaused ? SymbolRegular.Play20 : SymbolRegular.Pause20;

    public bool PauseButtonEnabled => _selectedMacro is not null
        && _selectedMacro.Macro.Type == MacroType.Recorded
        && IsSelectedPlaying
        && _status.Activity == EngineActivity.RunningMacro;

    public bool ShowPlaybackSpeed => IsSelectedPlaying && _status.Activity == EngineActivity.RunningMacro;

    public string PlaybackSpeedBadge => _selectedMacro is null
        ? "1×"
        : $"{SafeSpeed(_selectedMacro.Macro.PlaybackSpeed):0.##}×";

    public bool HasSelectedRecordedOrHold => _selectedMacro is not null;

    /// <summary>True while the live recording draft owns the selection (shows the listening state and lock banners).</summary>
    public bool IsRecordingSelected => _recordingDraft is not null && ReferenceEquals(_selectedMacro?.Macro, _recordingDraft);

    /// <summary>True during the optional pre-roll countdown (before Recording actually starts; no draft exists yet).</summary>
    public bool IsRecordingCountdown => _status.Activity == EngineActivity.CountdownRecording && _recordingDraft is null;

    /// <summary>Red recording banner is shown only for actual recording (the amber pre-roll panel owns the countdown).</summary>
    public bool IsRecordingBannerVisible => !IsRecordingCountdown && (_status.Activity == EngineActivity.Recording || _recordingDraft is not null);

    /// <summary>True whenever a recording (pre-roll countdown, recording, or live draft) is in progress; locks editing and library commands.</summary>
    public bool IsRecordingActive => _status.Activity is EngineActivity.Recording or EngineActivity.CountdownRecording || _recordingDraft is not null;

    private bool IsRecordingDraftLocked => IsRecordingActive;

    public bool HasRecordingDraft => _recordingDraft is not null;

    public bool CanEditSelected => _selectedMacro is not null && !IsSelectedPlaying && !IsRecordingDraftLocked;

    public string? EditLockedNotice => IsRecordingCountdown
        ? "Pre-roll — editing locked. Press F7 or Cancel to stop."
        : IsRecordingDraftLocked
            ? "Recording — editing locked. Stop recording to edit."
            : IsSelectedPlaying
                ? (IsPaused ? "Paused — editing locked. Stop playback to edit." : "Playing — editing locked. Stop playback to edit.")
                : null;

    public string? PlayBlockReason
    {
        get
        {
            if (_selectedMacro is null)
            {
                return null;
            }

            if (IsRecordingDraftLocked)
            {
                return IsRecordingCountdown
                    ? "Cancel the recording countdown before playing a macro."
                    : "Stop recording before playing a macro.";
            }

            if (_nameError is not null)
            {
                return _nameError;
            }

            var macro = _selectedMacro.Macro;
            if (macro.Type is MacroType.HoldToRepeat or MacroType.HoldKey)
            {
                return null;
            }

            if (macro.Actions.Count == 0)
            {
                return "No actions to play.";
            }

            if (macro.PlaybackMode == MacroPlaybackMode.RepeatCount && _repeatCountError is not null)
            {
                return _repeatCountError;
            }

            if (_loopGapError is not null)
            {
                return _loopGapError;
            }

            if (_playbackSpeedError is not null)
            {
                return _playbackSpeedError;
            }

            if (Actions.Any(a => a.HasError))
            {
                return "Fix highlighted action values first.";
            }

            if (macro.PlaybackMode == MacroPlaybackMode.LoopUntilStopped && macro.IterationDurationMs <= 0)
            {
                return "Loop duration must be above 0 ms.";
            }

            return null;
        }
    }

    public bool PlayButtonEnabled
    {
        get
        {
            if (_selectedMacro is null || IsRecordingDraftLocked)
            {
                return false;
            }

            if (IsSelectedPlaying)
            {
                return true;
            }

            if (_selectedMacro.Macro.Type is MacroType.HoldToRepeat or MacroType.HoldKey)
            {
                return false;
            }

            return PlayBlockReason is null;
        }
    }

    public string RecordButtonText => IsRecordingCountdown ? "Cancel" : IsRecordingActive ? "Stop recording" : "Record";

    public SymbolRegular RecordButtonGlyph => IsRecordingActive ? SymbolRegular.RecordStop20 : SymbolRegular.Record20;

    public string RecordHotkeyText => HotkeyDisplay.Format(_profile.RecordHotkey);

    public bool RecordHotkeyBound => _profile.RecordHotkey is not null;

    private string RecordFinishKey => _profile.RecordHotkey is null ? "F7" : HotkeyDisplay.Format(_profile.RecordHotkey);

    public string RecordToolTip => IsRecordingCountdown
        ? "Cancel countdown"
        : IsRecordingActive
            ? "Stop recording"
            : "Start recording";

    // --- Optional pre-roll countdown (EngineActivity.CountdownRecording) ---

    private double RecordingCountdownRemainingMs
    {
        get
        {
            var target = _status.TargetDurationMs ?? 0;
            if (double.IsNaN(target) || double.IsInfinity(target) || target <= 0)
            {
                return 0;
            }

            var elapsed = _status.ElapsedMs;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0)
            {
                elapsed = 0;
            }

            return Math.Max(0, target - elapsed);
        }
    }

    /// <summary>Large mono countdown readout for the pre-roll panel, e.g. "2.4s".</summary>
    public string RecordingCountdownSecondsText => $"{RecordingCountdownRemainingMs / 1000.0:0.0}s";

    /// <summary>One-line countdown description, e.g. "Recording starts in 2.4 s".</summary>
    public string RecordingCountdownText =>
        $"Recording starts in {RecordingCountdownRemainingMs / 1000.0:0.0} s";

    /// <summary>0–100 progress of the pre-roll countdown for the amber progress bar.</summary>
    public double RecordingCountdownProgress
    {
        get
        {
            var target = _status.TargetDurationMs ?? 0;
            if (double.IsNaN(target) || double.IsInfinity(target) || target <= 0)
            {
                return 0;
            }

            var elapsed = _status.ElapsedMs;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0)
            {
                elapsed = 0;
            }

            return Math.Clamp(elapsed / target * 100.0, 0, 100);
        }
    }

    // --- Live recording banner ---

    public string RecordingBannerTitle => "Recording";

    private bool IsListeningForFirstInput =>
        _recordingRawEvents == 0 && (_recordingDraft is null || _recordingDraft.Actions.Count == 0);

    public string RecordingBannerText
    {
        get
        {
            if (IsListeningForFirstInput)
            {
                return "Listening for first input…";
            }

            return $"Press {RecordFinishKey} or Stop recording to finish.";
        }
    }

    /// <summary>Live status line for the recording banner.</summary>
    public string RecordingStatusText
    {
        get
        {
            if (IsListeningForFirstInput)
            {
                return "Waiting for input";
            }

            var elapsed = MacroFormatting.FormatDuration(_recordingElapsedMs);
            var inputs = _recordingRawEvents == 1 ? "1 input" : $"{_recordingRawEvents} inputs";
            return $"{elapsed} · {inputs}";
        }
    }

    /// <summary>Recording banner "Undo last" button: enabled only during actual Recording with at least one captured action.</summary>
    public bool CanUndoLastRecordedAction =>
        _status.Activity == EngineActivity.Recording
        && _recordingDraft is not null
        && _recordingDraft.Actions.Count > 0;

    /// <summary>
    /// Removes the most recently completed captured action from the live recording (delegates to the engine, which
    /// emits a fresh RecordingProgress snapshot that updates the draft in place). Shows an info toast when nothing
    /// can be undone (not recording, a captured key/button is still held, or there are no actions yet).
    /// </summary>
    public void UndoLastRecordedAction()
    {
        var recording = _status.Activity == EngineActivity.Recording;
        try
        {
            var live = _main.Engine.Status;
            if (live is not null)
            {
                recording = live.Activity == EngineActivity.Recording;
            }
        }
        catch
        {
            // Fall back to the last observed status.
        }

        if (!recording)
        {
            return;
        }

        bool removed;
        try
        {
            removed = _main.Engine.RemoveLastRecordedAction();
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't undo the last recorded action: " + ex.Message, ToastKind.Warning);
            return;
        }

        if (!removed)
        {
            _main.ShowToast("Release held inputs before undo.", ToastKind.Info);
        }
    }

    // ------------------------------------------------------------------
    // Commands: library
    // ------------------------------------------------------------------

    private void NewMacro()
    {
        if (IsRecordingDraftLocked)
        {
            return;
        }

        var macro = new MacroDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = UniqueNumberedName("Macro"),
            Type = MacroType.Recorded,
            Actions = new List<MacroAction> { MacroAction.WaitAction(500) },
            PlaybackMode = MacroPlaybackMode.Once,
            RepeatCount = 1,
            LoopGapMs = 0,
            PlaybackSpeed = 1.0,
            Trigger = null,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        _profile.Macros.Add(macro);
        ResetSearchSilently();
        RebuildLibrary(macro.Id);
        _main.ConfigureEngine();
        _main.MarkDirty(macro.Id);
        _main.SaveNow();
        _main.ShowToast($"Created '{macro.Name}'.", ToastKind.Success);
    }

    private void NewHoldKeyMacro()
    {
        if (IsRecordingDraftLocked)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var macro = new MacroDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = UniqueNumberedName("Hold Key"),
            Description = "Holds a key or mouse button while its trigger is held.",
            Type = MacroType.HoldKey,
            Actions = new List<MacroAction>(),
            HoldKey = new HoldKeyConfig
            {
                TargetKind = InputTargetKind.Key,
                Code = HotkeyDefaults.VkLShift,
                ScanCode = HotkeyDefaults.ScanLShift,
            },
            PlaybackMode = MacroPlaybackMode.Once,
            RepeatCount = 1,
            LoopGapMs = 0,
            PlaybackSpeed = 1.0,
            Trigger = null,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _profile.Macros.Add(macro);
        ResetSearchSilently();
        RebuildLibrary(macro.Id);
        _main.ConfigureEngine();
        _main.MarkDirty(macro.Id);
        _main.SaveNow();
        _main.ShowToast($"Created '{macro.Name}'.", ToastKind.Success);
    }

    private void AddTrigger()
    {
        if (_selectedMacro is null || !CanEditSelected || IsRecordingDraftLocked)
        {
            return;
        }

        var macro = _selectedMacro.Macro;
        PushUndoSnapshot();
        macro.AdditionalTriggers ??= new List<HotkeyBinding?>();
        macro.AdditionalTriggers.Add(null);
        _selectedMacro.RebuildTriggerSlots();
        OnMacroEdited(_selectedMacro, structural: false);
        OnPropertyChanged(nameof(TriggerSlots));
        OnPropertyChanged(nameof(HasTriggerSlots));
        OnPropertyChanged(nameof(TriggerHelpText));
        _main.ShowToast("Trigger slot added.", ToastKind.Info);
    }

    internal void RemoveTrigger(MacroItemViewModel item, int index)
    {
        if (!CanEditSelected || IsRecordingDraftLocked || !ReferenceEquals(item, _selectedMacro))
        {
            return;
        }

        var macro = item.Macro;
        if (index <= 0)
        {
            PushUndoSnapshot();
            macro.Trigger = null;
        }
        else
        {
            var extraIndex = index - 1;
            if (macro.AdditionalTriggers is null || extraIndex < 0 || extraIndex >= macro.AdditionalTriggers.Count)
            {
                return;
            }

            PushUndoSnapshot();
            macro.AdditionalTriggers.RemoveAt(extraIndex);
        }

        item.RebuildTriggerSlots();
        OnMacroEdited(item, structural: false);
        OnPropertyChanged(nameof(TriggerSlots));
        OnPropertyChanged(nameof(HasTriggerSlots));
        OnPropertyChanged(nameof(TriggerHelpText));
    }

    private void ImportMacro()
    {
        if (IsRecordingDraftLocked)
        {
            return;
        }

        var store = _main.Store;
        if (!_main.PersistenceEnabled || store is null)
        {
            _main.ShowToast("Saving is off this session, so importing isn't available.", ToastKind.Warning);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Import macro",
            Filter = "Keyline macro (*.acmacro)|*.acmacro|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        MacroDefinition imported;
        try
        {
            imported = store.ImportMacro(dialog.FileName);
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't import the macro: " + ex.Message, ToastKind.Error);
            return;
        }

        if (imported is null)
        {
            _main.ShowToast("The selected file didn't contain a macro.", ToastKind.Error);
            return;
        }

        imported.Id = Guid.NewGuid().ToString("N");
        imported.Trigger = null;
        imported.AdditionalTriggers = new List<HotkeyBinding?>();
        imported.Actions ??= new List<MacroAction>();
        imported.AdditionalTriggers ??= new List<HotkeyBinding?>();
        if (string.IsNullOrWhiteSpace(imported.Name))
        {
            imported.Name = "Imported macro";
        }

        imported.Name = UniqueName(_profile, imported.Name.Trim());
        imported.PlaybackSpeed = Math.Clamp(imported.PlaybackSpeed <= 0 ? 1.0 : imported.PlaybackSpeed, MacroSpeedLimits.Min, MacroSpeedLimits.Max);
        if (imported.Type == MacroType.HoldToRepeat && imported.HoldToRepeat is null)
        {
            imported.HoldToRepeat = new HoldToRepeatConfig();
        }

        if (imported.Type == MacroType.HoldKey)
        {
            imported.HoldKey ??= new HoldKeyConfig();
        }

        imported.CreatedAt = DateTimeOffset.UtcNow;
        imported.UpdatedAt = DateTimeOffset.UtcNow;

        _profile.Macros.Add(imported);
        ResetSearchSilently();
        RebuildLibrary(imported.Id);
        _main.ConfigureEngine();
        _main.MarkDirty(imported.Id);
        _main.SaveNow();
        _main.ShowToast($"Imported '{imported.Name}'.", ToastKind.Success);
    }

    private void ExportMacro()
    {
        var item = _selectedMacro;
        var store = _main.Store;
        if (item is null || IsRecordingDraftLocked)
        {
            return;
        }

        if (!_main.PersistenceEnabled || store is null)
        {
            _main.ShowToast("Saving is off this session, so exporting isn't available.", ToastKind.Warning);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export macro",
            Filter = "Keyline macro (*.acmacro)|*.acmacro",
            DefaultExt = ".acmacro",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = SanitizeFileName(item.Name) + ".acmacro",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            store.ExportMacro(item.Macro, dialog.FileName);
            _main.ShowToast($"Exported '{item.Name}'.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't export the macro: " + ex.Message, ToastKind.Error);
        }
    }

    private void DuplicateMacro()
    {
        var item = _selectedMacro;
        if (item is null || IsRecordingDraftLocked)
        {
            return;
        }

        var source = item.Macro;
        MacroDefinition copy;
        try
        {
            copy = source.Clone();
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't duplicate the macro: " + ex.Message, ToastKind.Error);
            return;
        }

        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = UniqueName(_profile, source.Name + " copy");
        copy.Trigger = null;
        copy.AdditionalTriggers = new List<HotkeyBinding?>();
        copy.CreatedAt = DateTimeOffset.UtcNow;
        copy.UpdatedAt = DateTimeOffset.UtcNow;

        var index = _profile.Macros.IndexOf(source);
        _profile.Macros.Insert(index >= 0 ? index + 1 : _profile.Macros.Count, copy);

        ResetSearchSilently();
        RebuildLibrary(copy.Id);
        _main.ConfigureEngine();
        _main.MarkDirty(copy.Id);
        _main.SaveNow();
        _main.ShowToast($"Duplicated as '{copy.Name}'.", ToastKind.Success);
    }

    private void DeleteMacro()
    {
        var item = _selectedMacro;
        if (item is null || IsRecordingDraftLocked)
        {
            return;
        }

        var macro = item.Macro;
        var name = macro.Name;
        var deleteId = macro.Id;

        _main.Confirm(
            "Delete macro?",
            $"Delete '{name}'? This can't be undone.",
            "Delete",
            danger: true,
            onConfirm: () =>
            {
                if (item.IsPlaying)
                {
                    try
                    {
                        _main.Engine.StopMacro();
                    }
                    catch
                    {
                        // Continue deleting even if stopping fails.
                    }
                }

                EndKeyCapture();
                var index = _profile.Macros.IndexOf(macro);
                _profile.Macros.Remove(macro);

                if (_main.PersistenceEnabled && _main.Store is not null)
                {
                    try
                    {
                        _main.Store.DeleteMacro(_profile.Id, deleteId);
                    }
                    catch (Exception ex)
                    {
                        _main.ShowToast("Macro removed, but its file couldn't be deleted: " + ex.Message, ToastKind.Warning);
                    }
                }

                var next = _profile.Macros.Count == 0
                    ? null
                    : _profile.Macros[Math.Clamp(index, 0, _profile.Macros.Count - 1)].Id;

                _selectedMacro = null;
                RebuildLibrary(next);
                _main.ConfigureEngine();
                _main.MarkDirty();
                _main.SaveNow();
                _main.ShowToast($"Deleted '{name}'.", ToastKind.Info);
            });
    }

    // ------------------------------------------------------------------
    // Commands: timeline editing (Timeline 2.0)
    // ------------------------------------------------------------------

    private void InsertWait()
    {
        if (_selectedMacro is null || !IsRecordedSelected || !CanEditSelected || IsRecordingSelected)
        {
            return;
        }

        EndKeyCapture();
        var macro = _selectedMacro.Macro;
        var wait = MacroAction.WaitAction(500);
        var insertAt = _selectedAction is not null ? Actions.IndexOf(_selectedAction) + 1 : macro.Actions.Count;
        if (insertAt <= 0 || insertAt > macro.Actions.Count)
        {
            insertAt = macro.Actions.Count;
        }

        PushUndoSnapshot();
        macro.Actions.Insert(insertAt, wait);
        var vm = new MacroActionViewModel(this, wait, insertAt);
        _suppressSelection = true;
        try
        {
            Actions.Insert(insertAt, vm);
            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        ApplySelectionState(new[] { vm }, vm, vm);
        OnMacroEdited(_selectedMacro, structural: true);
    }

    /// <summary>Row delete button: deletes the row, or the whole selection when the row belongs to a multi-selection.</summary>
    internal void DeleteAction(MacroActionViewModel actionVm)
    {
        if (_selectedMacro is null || !CanEditSelected || !IsRecordedSelected || IsRecordingSelected)
        {
            return;
        }

        if (!Actions.Contains(actionVm))
        {
            return;
        }

        if (_selectedActions.Count > 1 && _selectedActions.Contains(actionVm))
        {
            DeleteSelectedActions();
            return;
        }

        DeleteActionsCore(new[] { actionVm });
    }

    /// <summary>
    /// Row duplicate button: inserts a copy immediately after the row (or duplicates the whole selection when the
    /// row belongs to a multi-selection) and selects the new rows.
    /// </summary>
    internal void DuplicateAction(MacroActionViewModel actionVm)
    {
        if (_selectedMacro is null || !CanEditSelected || !IsRecordedSelected || IsRecordingSelected)
        {
            return;
        }

        if (!Actions.Contains(actionVm))
        {
            return;
        }

        if (_selectedActions.Count > 1 && _selectedActions.Contains(actionVm))
        {
            DuplicateSelectedActions();
            return;
        }

        EndKeyCapture();
        var macro = _selectedMacro.Macro;
        var index = Actions.IndexOf(actionVm);
        PushUndoSnapshot();
        var clone = actionVm.Action.Clone();
        var insertAt = index + 1;
        macro.Actions.Insert(insertAt, clone);
        var vm = new MacroActionViewModel(this, clone, insertAt);
        _suppressSelection = true;
        try
        {
            Actions.Insert(insertAt, vm);
            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        ApplySelectionState(new[] { vm }, vm, vm);
        OnMacroEdited(_selectedMacro, structural: true);
    }

    /// <summary>
    /// Moves the action at <paramref name="oldIndex"/> so it ends up before <paramref name="insertIndex"/>
    /// (0..count, measured in the list as it was before removal). Returns true when the order changed.
    /// </summary>
    public bool MoveAction(int oldIndex, int insertIndex)
    {
        if (_selectedMacro is null || !CanEditSelected || !IsRecordedSelected || IsRecordingSelected)
        {
            return false;
        }

        var macro = _selectedMacro.Macro;
        var count = Actions.Count;
        if (oldIndex < 0 || oldIndex >= count)
        {
            return false;
        }

        insertIndex = Math.Clamp(insertIndex, 0, count);
        if (insertIndex > oldIndex)
        {
            insertIndex--;
        }

        insertIndex = Math.Clamp(insertIndex, 0, count - 1);
        if (insertIndex == oldIndex)
        {
            return false;
        }

        EndKeyCapture();
        PushUndoSnapshot();
        var movedVm = Actions[oldIndex];
        var movedAction = macro.Actions[oldIndex];
        macro.Actions.RemoveAt(oldIndex);
        macro.Actions.Insert(insertIndex, movedAction);
        _suppressSelection = true;
        try
        {
            Actions.Move(oldIndex, insertIndex);
            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        ApplySelectionState(new[] { movedVm }, movedVm, movedVm);
        OnMacroEdited(_selectedMacro, structural: true);
        return true;
    }

    /// <summary>
    /// Drag-drop entry point. When the dragged row is part of a multi-selection the whole selected block moves
    /// together (preserving relative order and selection); otherwise only that row moves.
    /// <paramref name="insertIndex"/> is the insertion slot (0..count) in the list before removal.
    /// </summary>
    public bool MoveSelectionForDrop(MacroActionViewModel dragged, int insertIndex)
    {
        if (_selectedMacro is null || !CanEditSelected || !IsRecordedSelected || IsRecordingSelected)
        {
            return false;
        }

        if (_selectedActions.Count <= 1 || !_selectedActions.Contains(dragged))
        {
            return MoveAction(dragged.ActionIndex, insertIndex);
        }

        EndKeyCapture();
        var macro = _selectedMacro.Macro;
        var count = Actions.Count;
        insertIndex = Math.Clamp(insertIndex, 0, count);

        // Selected rows in timeline order, plus the slot among the non-selected rows.
        var selectedOrdered = Actions.Where(a => _selectedActions.Contains(a)).ToList();
        if (selectedOrdered.Count == 0)
        {
            return false;
        }

        var selectedBefore = 0;
        for (var i = 0; i < insertIndex; i++)
        {
            if (_selectedActions.Contains(Actions[i]))
            {
                selectedBefore++;
            }
        }

        var remaining = Actions.Where(a => !_selectedActions.Contains(a)).ToList();
        var adjusted = Math.Clamp(insertIndex - selectedBefore, 0, remaining.Count);
        var newOrder = remaining.Take(adjusted)
            .Concat(selectedOrdered)
            .Concat(remaining.Skip(adjusted))
            .ToList();
        if (newOrder.SequenceEqual(Actions))
        {
            return false;
        }

        PushUndoSnapshot();
        var actionOrder = newOrder.Select(vm => vm.Action).ToList();
        macro.Actions.Clear();
        macro.Actions.AddRange(actionOrder);
        _suppressSelection = true;
        try
        {
            Actions.Clear();
            foreach (var vm in newOrder)
            {
                Actions.Add(vm);
            }

            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        ApplySelectionState(selectedOrdered, dragged, dragged);
        OnMacroEdited(_selectedMacro, structural: true);
        _main.SaveNow();
        return true;
    }

    /// <summary>
    /// Moves every selected action one slot up (<paramref name="delta"/> = -1) or down (+1), preserving relative
    /// order. Alt+Up / Alt+Down. Returns true when the order changed.
    /// </summary>
    public bool MoveSelectedActions(int delta)
    {
        if (_selectedMacro is null || !CanEditSelected || !IsRecordedSelected || IsRecordingSelected
            || _selectedActions.Count == 0 || delta == 0)
        {
            return false;
        }

        var swaps = PlanSelectionMoves(delta);
        if (swaps.Count == 0)
        {
            return false;
        }

        EndKeyCapture();
        PushUndoSnapshot();
        var macro = _selectedMacro.Macro;
        _suppressSelection = true;
        try
        {
            foreach (var (from, to) in swaps)
            {
                Actions.Move(from, to);
                var action = macro.Actions[from];
                macro.Actions.RemoveAt(from);
                macro.Actions.Insert(to, action);
            }

            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        // Same view-model instances stay selected; just refresh visual + command state.
        ApplySelectionState(_selectedActions.ToList(), _selectedAction, _selectionAnchor, updateAnchor: false);
        OnMacroEdited(_selectedMacro, structural: true);
        _main.SaveNow();
        return true;
    }

    private bool CanMoveSelection(int delta)
    {
        if (_selectedActions.Count == 0 || Actions.Count < 2)
        {
            return false;
        }

        return PlanSelectionMoves(delta).Count > 0;
    }

    /// <summary>Simulates the adjacent swaps for moving the selection one slot up/down without touching the model.</summary>
    private List<(int From, int To)> PlanSelectionMoves(int delta)
    {
        var swaps = new List<(int From, int To)>();
        var order = Actions.ToList();
        if (delta < 0)
        {
            for (var i = 0; i < order.Count; i++)
            {
                var vm = order[i];
                if (!_selectedActions.Contains(vm) || i == 0 || _selectedActions.Contains(order[i - 1]))
                {
                    continue;
                }

                (order[i - 1], order[i]) = (order[i], order[i - 1]);
                swaps.Add((i, i - 1));
            }
        }
        else
        {
            for (var i = order.Count - 1; i >= 0; i--)
            {
                var vm = order[i];
                if (!_selectedActions.Contains(vm) || i == order.Count - 1 || _selectedActions.Contains(order[i + 1]))
                {
                    continue;
                }

                (order[i + 1], order[i]) = (order[i], order[i + 1]);
                swaps.Add((i, i + 1));
            }
        }

        return swaps;
    }

    /// <summary>Copies the selected actions (deep clones) into the editor's internal clipboard.</summary>
    public void CopySelectedActions()
    {
        if (!CanCopySelection)
        {
            return;
        }

        var ordered = Actions.Where(a => _selectedActions.Contains(a)).ToList();
        if (ordered.Count == 0)
        {
            return;
        }

        _actionClipboard.Clear();
        foreach (var action in ordered)
        {
            _actionClipboard.Add(action.Action.Clone());
        }

        RaiseSelectionComputed();
    }

    /// <summary>Pastes the internal clipboard after the last selected action (or appends) and selects the new rows.</summary>
    public bool PasteActions()
    {
        if (!CanPasteActions || _actionClipboard.Count == 0)
        {
            return false;
        }

        EndKeyCapture();
        return InsertClonesAfterSelection(_actionClipboard);
    }

    /// <summary>Duplicates all selected actions right after the last selected row and selects the copies.</summary>
    public bool DuplicateSelectedActions()
    {
        if (!CanEditSelection)
        {
            return false;
        }

        var ordered = Actions.Where(a => _selectedActions.Contains(a)).ToList();
        if (ordered.Count == 0)
        {
            return false;
        }

        EndKeyCapture();
        var clones = ordered.Select(a => a.Action.Clone()).ToList();
        return InsertClonesAfterSelection(clones);
    }

    private bool InsertClonesAfterSelection(IReadOnlyList<MacroAction> templates)
    {
        if (_selectedMacro is null || templates.Count == 0)
        {
            return false;
        }

        var macro = _selectedMacro.Macro;
        var count = Actions.Count;
        var lastSelected = -1;
        for (var i = 0; i < count; i++)
        {
            if (_selectedActions.Contains(Actions[i]))
            {
                lastSelected = i;
            }
        }

        var insertAt = Math.Clamp(lastSelected + 1, 0, count);
        PushUndoSnapshot();
        var newVms = new List<MacroActionViewModel>(templates.Count);
        _suppressSelection = true;
        try
        {
            var offset = insertAt;
            foreach (var template in templates)
            {
                var clone = template.Clone();
                macro.Actions.Insert(offset, clone);
                var vm = new MacroActionViewModel(this, clone, offset);
                Actions.Insert(offset, vm);
                newVms.Add(vm);
                offset++;
            }

            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        var primary = newVms[0];
        ApplySelectionState(newVms, primary, primary);
        OnMacroEdited(_selectedMacro, structural: true);
        _main.SaveNow();
        return true;
    }

    /// <summary>Deletes every selected action, selecting the nearest remaining row.</summary>
    public bool DeleteSelectedActions()
    {
        if (!CanEditSelection)
        {
            return false;
        }

        var targets = Actions.Where(a => _selectedActions.Contains(a)).ToList();
        if (targets.Count == 0)
        {
            return false;
        }

        EndKeyCapture();
        return DeleteActionsCore(targets);
    }

    private bool DeleteActionsCore(IReadOnlyList<MacroActionViewModel> targets)
    {
        if (_selectedMacro is null || targets.Count == 0)
        {
            return false;
        }

        var macro = _selectedMacro.Macro;
        var targetSet = new HashSet<MacroActionViewModel>(targets);
        var minIndex = int.MaxValue;
        for (var i = 0; i < Actions.Count; i++)
        {
            if (targetSet.Contains(Actions[i]))
            {
                minIndex = Math.Min(minIndex, i);
            }
        }

        if (minIndex == int.MaxValue)
        {
            return false;
        }

        EndKeyCapture();
        PushUndoSnapshot();
        _suppressSelection = true;
        try
        {
            for (var i = Actions.Count - 1; i >= 0; i--)
            {
                if (!targetSet.Contains(Actions[i]))
                {
                    continue;
                }

                Actions.RemoveAt(i);
                macro.Actions.RemoveAt(i);
            }

            ReindexActions();
        }
        finally
        {
            _suppressSelection = false;
        }

        var next = Actions.Count == 0 ? null : Actions[Math.Clamp(minIndex, 0, Actions.Count - 1)];
        ApplySelectionState(
            next is null ? Array.Empty<MacroActionViewModel>() : new[] { next },
            next,
            next);
        OnMacroEdited(_selectedMacro, structural: true);
        _main.SaveNow();
        return true;
    }

    public void BeginKeyCapture(MacroActionViewModel actionVm)
    {
        if (_selectedMacro is null || !CanEditSelected || !actionVm.IsKeyAction)
        {
            return;
        }

        EndKeyCapture();
        if (!_selectedActions.Contains(actionVm))
        {
            ApplySelectionState(new[] { actionVm }, actionVm, actionVm);
        }
        else if (!ReferenceEquals(_selectedAction, actionVm))
        {
            ApplySelectionState(_selectedActions.ToList(), actionVm, _selectionAnchor, updateAnchor: false);
        }

        CapturingAction = actionVm;
        actionVm.BeginKeyCapture();
    }

    public void CaptureFixedPointForAction(MacroActionViewModel actionVm)
    {
        if (_selectedMacro is null || !CanEditSelected || !actionVm.IsMousePress)
        {
            return;
        }

        try
        {
            ApplyPickedFixedPoint(actionVm, _main.Engine.GetCursorPosition());
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't read the cursor position: " + ex.Message, ToastKind.Error);
        }
    }

    public void ApplyPickedFixedPoint(MacroActionViewModel actionVm, CursorPoint point)
    {
        if (_selectedMacro is null || !CanEditSelected || !actionVm.IsMousePress)
        {
            return;
        }

        BeforeActionEdited(actionVm);
        actionVm.ApplyFixedPoint(point.X, point.Y);
        OnActionEdited(actionVm);
        _main.SaveNow();
        _main.ShowToast($"Click point set to {point.X}, {point.Y}", ToastKind.Success);
    }

    /// <summary>F5 capture hotkey on the Macro tab: applies the captured point to the selected mouse click action.</summary>
    public bool TryCaptureFixedPoint(CursorPoint point)
    {
        if (_selectedMacro?.Macro.Type != MacroType.Recorded)
        {
            return false;
        }

        var action = _selectedAction;
        if (action is null || !action.IsMousePress || !CanEditSelected)
        {
            return false;
        }

        ApplyPickedFixedPoint(action, point);
        return true;
    }

    public string CaptureHotkeyText => _profile.CapturePointHotkey is null
        ? "Not set"
        : HotkeyDisplay.Format(_profile.CapturePointHotkey);

    public bool CaptureHotkeyBound => _profile.CapturePointHotkey is not null;

    public string FixedPointCaptureHint => CaptureHotkeyBound
        ? $"blank = cursor · {CaptureHotkeyText} captures"
        : "blank = cursor";

    public void EndKeyCapture()
    {
        if (_capturingAction is null)
        {
            return;
        }

        _capturingAction.CancelKeyCapture();
        CapturingAction = null;
    }

    /// <summary>
    /// Captures the "before" snapshot for a per-action edit (key/button/delay/hold). Text-like bursts share a
    /// coalesce key so one editing session collapses into a single Undo step.
    /// </summary>
    internal void BeforeActionEdited(MacroActionViewModel actionVm, string? coalesceKey = null)
    {
        _ = actionVm;
        if (_selectedMacro is null || !IsRecordedSelected || !CanEditSelected || IsRecordingSelected)
        {
            return;
        }

        PushUndoSnapshot(coalesceKey);
    }

    internal void OnActionEdited(MacroActionViewModel actionVm)
    {
        _ = actionVm;
        if (_selectedMacro is null)
        {
            return;
        }

        OnMacroEdited(_selectedMacro, structural: false);
    }

    // ------------------------------------------------------------------
    // Timeline: multi-selection + undo/redo
    // ------------------------------------------------------------------

    /// <summary>
    /// Pointer selection entry point (row chrome and interactive controls). Ctrl toggles, Shift selects a
    /// contiguous range from the anchor, and a plain click selects a single row. When <paramref name="interactive"/>
    /// is true (TextBox / ComboBox / button inside the row) an existing multi-selection is kept and the row simply
    /// becomes the primary selection, so inline edits never destroy a bulk selection.
    /// </summary>
    public void HandleActionPointerDown(MacroActionViewModel action, bool ctrl, bool shift, bool interactive)
    {
        if (_selectedMacro is null || !Actions.Contains(action))
        {
            return;
        }

        if (interactive)
        {
            if (_selectedActions.Contains(action))
            {
                if (!ReferenceEquals(_selectedAction, action))
                {
                    ApplySelectionState(_selectedActions.ToList(), action, _selectionAnchor, updateAnchor: false);
                }
            }
            else
            {
                ApplySelectionState(new[] { action }, action, action);
            }

            return;
        }

        if (shift)
        {
            var anchor = _selectionAnchor is not null && Actions.Contains(_selectionAnchor)
                ? _selectionAnchor
                : _selectedAction ?? action;
            var anchorIndex = Actions.IndexOf(anchor);
            var targetIndex = Actions.IndexOf(action);
            if (anchorIndex < 0)
            {
                anchorIndex = targetIndex;
            }

            var low = Math.Min(anchorIndex, targetIndex);
            var high = Math.Max(anchorIndex, targetIndex);
            var range = new List<MacroActionViewModel>(high - low + 1);
            for (var i = low; i <= high; i++)
            {
                range.Add(Actions[i]);
            }

            ApplySelectionState(range, action, anchor, updateAnchor: false);
            return;
        }

        if (ctrl)
        {
            var next = Actions.Where(a => _selectedActions.Contains(a)).ToList();
            MacroActionViewModel? primary;
            if (!next.Remove(action))
            {
                next.Add(action);
                primary = action;
            }
            else
            {
                primary = ReferenceEquals(_selectedAction, action) ? next.FirstOrDefault() : _selectedAction;
            }

            // Keep timeline order in the selection set.
            var ordered = Actions.Where(a => next.Contains(a)).ToList();
            ApplySelectionState(ordered, primary, action);
            return;
        }

        if (_selectedActions.Contains(action) && _selectedActions.Count > 1)
        {
            // Plain click on a row inside a multi-selection: keep the block so it can be dragged; the view
            // collapses to this single row on mouse-up when no drag started.
            if (!ReferenceEquals(_selectedAction, action))
            {
                ApplySelectionState(_selectedActions.ToList(), action, _selectionAnchor, updateAnchor: false);
            }

            return;
        }

        ApplySelectionState(new[] { action }, action, action);
    }

    /// <summary>Collapses a multi-selection to a single row (plain click on an already multi-selected row without drag).</summary>
    public void CollapseSelectionTo(MacroActionViewModel action)
    {
        if (_selectedMacro is null || !Actions.Contains(action))
        {
            return;
        }

        if (_selectedActions.Count > 1 || !ReferenceEquals(_selectedAction, action))
        {
            ApplySelectionState(new[] { action }, action, action);
        }
    }

    /// <summary>Escape: collapses a multi-selection to the primary row, or clears a single-row selection.</summary>
    public void ClearActionSelection()
    {
        if (_selectedActions.Count == 0 && _selectedAction is null)
        {
            return;
        }

        if (_selectedActions.Count > 1 && _selectedAction is not null)
        {
            ApplySelectionState(new[] { _selectedAction }, _selectedAction, _selectedAction);
        }
        else
        {
            ApplySelectionState(Array.Empty<MacroActionViewModel>(), null, null);
        }

        EndKeyCapture();
    }

    private void ApplySelectionState(
        IEnumerable<MacroActionViewModel> selected,
        MacroActionViewModel? primary,
        MacroActionViewModel? anchor,
        bool updateAnchor = true)
    {
        var next = new HashSet<MacroActionViewModel>();
        foreach (var action in selected)
        {
            if (action is not null && Actions.Contains(action))
            {
                next.Add(action);
            }
        }

        if (primary is not null && !next.Contains(primary))
        {
            if (Actions.Contains(primary))
            {
                next.Add(primary);
            }
            else
            {
                primary = null;
            }
        }

        foreach (var action in _selectedActions)
        {
            if (!next.Contains(action))
            {
                action.SetSelectionState(false, false);
            }
        }

        foreach (var action in next)
        {
            action.SetSelectionState(true, ReferenceEquals(action, primary));
        }

        _selectedActions.Clear();
        foreach (var action in next)
        {
            _selectedActions.Add(action);
        }

        _selectedAction = primary;
        if (updateAnchor)
        {
            _selectionAnchor = anchor ?? primary;
        }
        else if (_selectionAnchor is not null && !Actions.Contains(_selectionAnchor))
        {
            _selectionAnchor = primary;
        }

        OnPropertyChanged(nameof(SelectedAction));
        OnPropertyChanged(nameof(HasSelectedAction));
        RaiseSelectionComputed();
    }

    private void RaiseSelectionComputed()
    {
        OnPropertyChanged(nameof(HasActionSelection));
        OnPropertyChanged(nameof(HasMultiActionSelection));
        OnPropertyChanged(nameof(SelectedActionCount));
        OnPropertyChanged(nameof(SelectionCountText));
        OnPropertyChanged(nameof(ShowSelectionStrip));
        OnPropertyChanged(nameof(HasClipboardActions));
        OnPropertyChanged(nameof(CanCopySelection));
        OnPropertyChanged(nameof(CanEditSelection));
        OnPropertyChanged(nameof(CanPasteActions));
        OnPropertyChanged(nameof(CanMoveSelectionUp));
        OnPropertyChanged(nameof(CanMoveSelectionDown));
        RelayCommand.Requery();
    }

    private void ReindexActions()
    {
        for (var i = 0; i < Actions.Count; i++)
        {
            Actions[i].SetIndex(i);
        }
    }

    // ------------------------------------------------------------------
    // Timeline: undo / redo history
    // ------------------------------------------------------------------

    public bool CanUndo => _history.CanUndo && CanEditSelected && !IsRecordingSelected;

    public bool CanRedo => _history.CanRedo && CanEditSelected && !IsRecordingSelected;

    /// <summary>Ends the current text-edit coalescing burst (call on field lost-focus / commit).</summary>
    public void NotifyEditBoundary() => _history.EndCoalescing();

    private void ClearEditHistory()
    {
        _history.Clear();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        RelayCommand.Requery();
    }

    private void RaiseHistoryComputed()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        RelayCommand.Requery();
    }

    /// <summary>
    /// Pushes the current model state as the "before" snapshot for an edit that is about to happen. Callers must
    /// invoke this before mutating the macro. A matching non-null <paramref name="coalesceKey"/> folds consecutive
    /// edits of the same field into one history entry.
    /// </summary>
    private void PushUndoSnapshot(string? coalesceKey = null)
    {
        var item = _selectedMacro;
        if (item is null || IsRecordingSelected || _recordingDraft is not null || !CanEditSelected)
        {
            return;
        }

        var snapshot = new MacroEditSnapshot(item.Macro.Clone(), _selectedAction?.ActionIndex);
        if (_history.Push(snapshot, coalesceKey))
        {
            RaiseHistoryComputed();
        }
    }

    private void Undo()
    {
        if (!CanUndo || _selectedMacro is null)
        {
            return;
        }

        EndKeyCapture();
        var current = new MacroEditSnapshot(_selectedMacro.Macro.Clone(), _selectedAction?.ActionIndex);
        var target = _history.Undo(current);
        if (target is null)
        {
            RaiseHistoryComputed();
            return;
        }

        RestoreSnapshot(target);
    }

    private void Redo()
    {
        if (!CanRedo || _selectedMacro is null)
        {
            return;
        }

        EndKeyCapture();
        var current = new MacroEditSnapshot(_selectedMacro.Macro.Clone(), _selectedAction?.ActionIndex);
        var target = _history.Redo(current);
        if (target is null)
        {
            RaiseHistoryComputed();
            return;
        }

        RestoreSnapshot(target);
    }

    private void RestoreSnapshot(MacroEditSnapshot snapshot)
    {
        var item = _selectedMacro;
        if (item is null)
        {
            return;
        }

        var macro = item.Macro;
        var restored = snapshot.Macro;
        var now = DateTimeOffset.UtcNow;

        // Copy restored state onto the live MacroDefinition instance held by the profile / Explorer row.
        macro.Name = restored.Name;
        macro.Description = restored.Description;
        macro.Type = restored.Type;
        macro.Actions = restored.Actions.Select(a => a.Clone()).ToList();
        macro.HoldToRepeat = restored.HoldToRepeat?.Clone();
        macro.HoldKey = restored.HoldKey?.Clone();
        macro.Trigger = restored.Trigger;
        macro.AdditionalTriggers = restored.AdditionalTriggers?.Select(t => t).ToList() ?? new List<HotkeyBinding?>();
        macro.HoldToRun = restored.HoldToRun;
        macro.PlaybackMode = restored.PlaybackMode;
        macro.RepeatCount = restored.RepeatCount;
        macro.LoopGapMs = restored.LoopGapMs;
        macro.PlaybackSpeed = restored.PlaybackSpeed;
        try
        {
            macro.UpdatedAt = now;
        }
        catch
        {
            // Ignore timestamp failures.
        }

        // Reload fields, action VMs and the primary selection from the snapshot (no history push).
        ReloadSelected(selectFirst: false, selectActionIndex: snapshot.SelectedActionIndex);
        item.RebuildTriggerSlots();
        item.RefreshTrigger();
        item.Refresh();
        if (ReferenceEquals(item, _selectedMacro))
        {
            RaiseSelectedComputed();
        }

        _main.ConfigureEngine();
        _main.MarkDirty(macro.Id);
        _main.SaveNow();
        RaiseHistoryComputed();
    }

    internal void OnMacroEdited(MacroItemViewModel item, bool structural)
    {
        try
        {
            item.Macro.UpdatedAt = DateTimeOffset.UtcNow;
        }
        catch
        {
            // Ignore timestamp failures.
        }

        item.Refresh();
        if (ReferenceEquals(item, _selectedMacro))
        {
            item.RefreshTrigger();
            RaiseSelectedComputed();
        }

        _main.ConfigureEngine();
        _main.MarkDirty(item.Macro.Id);
    }

    private void RaiseSelectedComputed()
    {
        OnPropertyChanged(nameof(BreadcrumbText));
        OnPropertyChanged(nameof(DurationSummary));
        OnPropertyChanged(nameof(PlaybackError));
        OnPropertyChanged(nameof(HasPlaybackError));
        OnPropertyChanged(nameof(InspectorMetaText));
        OnPropertyChanged(nameof(TimelineEmpty));
        OnPropertyChanged(nameof(IsRecordingEmpty));
        OnPropertyChanged(nameof(IsRecordingSelected));
        OnPropertyChanged(nameof(HasActions));
        OnPropertyChanged(nameof(ActionCountText));
        OnPropertyChanged(nameof(TimelineDurationText));
        OnPropertyChanged(nameof(InsertWaitEnabled));
        OnPropertyChanged(nameof(HoldSummary));
        OnPropertyChanged(nameof(HoldTargetText));
        OnPropertyChanged(nameof(HoldTriggerHint));
        OnPropertyChanged(nameof(HoldTriggerMissing));
        OnPropertyChanged(nameof(HoldKeyTargetText));
        OnPropertyChanged(nameof(HoldKeyIsKey));
        OnPropertyChanged(nameof(HoldKeyIsMouse));
        OnPropertyChanged(nameof(HoldKeyKeyFieldText));
        OnPropertyChanged(nameof(HoldKeyMouseButtonIndex));
        OnPropertyChanged(nameof(HoldKeySummary));
        OnPropertyChanged(nameof(HoldKeyTriggerHint));
        OnPropertyChanged(nameof(HoldKeyTriggerMissing));
        OnPropertyChanged(nameof(IsHoldSelected));
        OnPropertyChanged(nameof(IsHoldKeySelected));
        OnPropertyChanged(nameof(ShowHoldProperties));
        OnPropertyChanged(nameof(TriggerSlots));
        OnPropertyChanged(nameof(HasTriggerSlots));
        OnPropertyChanged(nameof(PlaybackSpeedBadge));
        OnPropertyChanged(nameof(IsTapToRun));
        OnPropertyChanged(nameof(IsHoldToRun));
        OnPropertyChanged(nameof(HoldToRunCaption));
        OnPropertyChanged(nameof(TriggerDescription));
        OnPropertyChanged(nameof(TriggerHelpText));
        OnPropertyChanged(nameof(PrimaryHotkeyText));
        OnPropertyChanged(nameof(PrimaryHotkeyBound));
        OnPropertyChanged(nameof(StopHotkeyText));
        OnPropertyChanged(nameof(StopHotkeyBound));
        RaisePlayComputed();
    }

    private void RaisePlayComputed()
    {
        OnPropertyChanged(nameof(PlayBlockReason));
        OnPropertyChanged(nameof(PlayButtonEnabled));
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(PlayButtonGlyph));
        OnPropertyChanged(nameof(PauseButtonText));
        OnPropertyChanged(nameof(PauseButtonGlyph));
        OnPropertyChanged(nameof(PauseButtonEnabled));
        OnPropertyChanged(nameof(ShowPlaybackSpeed));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(PlayButtonToolTip));
        OnPropertyChanged(nameof(CanEditSelected));
        OnPropertyChanged(nameof(EditLockedNotice));
        OnPropertyChanged(nameof(InsertWaitEnabled));
        OnPropertyChanged(nameof(IsRecordingSelected));
        OnPropertyChanged(nameof(IsRecordingEmpty));
        OnPropertyChanged(nameof(TimelineEmpty));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(RecordToolTip));
        OnPropertyChanged(nameof(CanUndoLastRecordedAction));
        RaiseSelectionComputed();
    }

    // ------------------------------------------------------------------
    // Playback
    // ------------------------------------------------------------------

    private void TogglePlay()
    {
        var item = _selectedMacro;
        if (item is null || IsRecordingDraftLocked)
        {
            return;
        }

        if (IsSelectedPlaying)
        {
            _main.StopMacroFromUi();
            return;
        }

        if (item.Macro.Type is MacroType.HoldToRepeat or MacroType.HoldKey)
        {
            return;
        }

        if (!PlayButtonEnabled)
        {
            var reason = PlayBlockReason;
            if (!string.IsNullOrEmpty(reason))
            {
                _main.ShowToast(reason!, ToastKind.Warning);
            }

            return;
        }

        _main.PlayMacroFromUi(item.Macro);
    }

    // ------------------------------------------------------------------
    // Triggers
    // ------------------------------------------------------------------

    internal string? TrySetTriggerAt(MacroItemViewModel item, int index, HotkeyBinding? candidate)
    {
        var macro = item.Macro;
        if (IsRecordingDraftLocked)
        {
            return "Stop recording before changing a trigger.";
        }

        if (item.IsPlaying)
        {
            return "Stop playback before changing the trigger.";
        }

        var clone = _profile.Clone();
        var cloneMacro = clone.Macros.FirstOrDefault(m => m.Id == macro.Id);
        if (cloneMacro is null)
        {
            return "This macro no longer exists.";
        }

        if (index <= 0)
        {
            cloneMacro.Trigger = candidate;
        }
        else
        {
            var extraIndex = index - 1;
            cloneMacro.AdditionalTriggers ??= new List<HotkeyBinding?>();
            while (cloneMacro.AdditionalTriggers.Count <= extraIndex)
            {
                cloneMacro.AdditionalTriggers.Add(null);
            }

            cloneMacro.AdditionalTriggers[extraIndex] = candidate;
        }

        ValidationResult validation;
        try
        {
            validation = ProfileValidator.ValidateHotkeys(clone, _main.Settings.ProfileSwitchHotkey);
        }
        catch (Exception ex)
        {
            return "Couldn't validate the hotkey: " + ex.Message;
        }

        if (!validation.IsValid)
        {
            // Make the conflict with the primary action hotkey read clearly.
            return FormatHotkeyValidationError(validation.ErrorSummary);
        }

        var existing = index <= 0
            ? macro.Trigger
            : (macro.AdditionalTriggers is not null && index - 1 < macro.AdditionalTriggers.Count
                ? macro.AdditionalTriggers[index - 1]
                : null);
        if (!Equals(existing, candidate) && ReferenceEquals(item, _selectedMacro))
        {
            PushUndoSnapshot();
        }

        if (index <= 0)
        {
            macro.Trigger = candidate;
        }
        else
        {
            var extraIndex = index - 1;
            macro.AdditionalTriggers ??= new List<HotkeyBinding?>();
            while (macro.AdditionalTriggers.Count <= extraIndex)
            {
                macro.AdditionalTriggers.Add(null);
            }

            macro.AdditionalTriggers[extraIndex] = candidate;
        }

        OnMacroEdited(item, structural: false);
        if (ReferenceEquals(item, _selectedMacro))
        {
            OnPropertyChanged(nameof(TriggerSlots));
            OnPropertyChanged(nameof(HasTriggerSlots));
            OnPropertyChanged(nameof(HoldSummary));
            OnPropertyChanged(nameof(HoldTriggerHint));
            OnPropertyChanged(nameof(HoldTriggerMissing));
            OnPropertyChanged(nameof(HoldKeyTriggerHint));
            OnPropertyChanged(nameof(HoldKeyTriggerMissing));
            OnPropertyChanged(nameof(HoldKeySummary));
            OnPropertyChanged(nameof(TriggerDescription));
            OnPropertyChanged(nameof(TriggerHelpText));
        }

        return null;
    }

    internal static string FormatHotkeyValidationError(string message) => message.Replace(
        "Start/Stop Auto Clicker",
        "the primary action hotkey",
        StringComparison.Ordinal);

    public void RefreshTriggerDisplays()
    {
        foreach (var item in _items)
        {
            item.RefreshTrigger();
            item.Refresh();
        }

        OnPropertyChanged(nameof(HoldTriggerHint));
        OnPropertyChanged(nameof(HoldTriggerMissing));
        OnPropertyChanged(nameof(HoldKeyTriggerHint));
        OnPropertyChanged(nameof(HoldKeyTriggerMissing));
        OnPropertyChanged(nameof(HoldKeySummary));
        OnPropertyChanged(nameof(HoldKeyKeyFieldText));
        OnPropertyChanged(nameof(CaptureHotkeyText));
        OnPropertyChanged(nameof(CaptureHotkeyBound));
        OnPropertyChanged(nameof(FixedPointCaptureHint));
        OnPropertyChanged(nameof(PrimaryHotkeyText));
        OnPropertyChanged(nameof(PrimaryHotkeyBound));
        OnPropertyChanged(nameof(StopHotkeyText));
        OnPropertyChanged(nameof(StopHotkeyBound));
        OnPropertyChanged(nameof(TriggerDescription));
        OnPropertyChanged(nameof(TriggerHelpText));
        OnPropertyChanged(nameof(PlayButtonToolTip));
        OnPropertyChanged(nameof(HoldToRunCaption));
    }

    // ------------------------------------------------------------------
    // Recording
    // ------------------------------------------------------------------

    /// <summary>
    /// Called when the engine enters Recording (including via the global F7 hotkey from any tab). Creates or reuses
    /// the in-memory draft at index 0 of the profile, selects it and shows it in Explorer / timeline / Inspector.
    /// Does NOT mark the profile dirty or write the draft to disk.
    /// </summary>
    public void HandleRecordingStarted()
    {
        // Defensive: during the optional pre-roll countdown Recording has not started yet — never create a draft
        // (and never leave an orphan "Recording…" row behind if the countdown is cancelled).
        if (IsEngineCountingDown())
        {
            RaiseRecordingComputed();
            return;
        }

        if (_recordingDraft is not null && _profile.Macros.Contains(_recordingDraft))
        {
            if (!ReferenceEquals(_selectedMacro?.Macro, _recordingDraft))
            {
                ResetSearchSilently();
                ApplyFilter(_recordingDraft.Id);
            }

            RaiseRecordingComputed();
            return;
        }

        _recordingDraft = null;
        EnsureRecordingDraft();
    }

    private bool IsEngineCountingDown()
    {
        try
        {
            return _main.Engine.Status?.Activity == EngineActivity.CountdownRecording;
        }
        catch
        {
            return false;
        }
    }

    private void EnsureRecordingDraft()
    {
        if (_recordingDraft is not null && _profile.Macros.Contains(_recordingDraft))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var draft = new MacroDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Recording…",
            Type = MacroType.Recorded,
            Actions = new List<MacroAction>(),
            PlaybackMode = MacroPlaybackMode.Once,
            RepeatCount = 1,
            LoopGapMs = 0,
            PlaybackSpeed = 1.0,
            Trigger = null,
            AdditionalTriggers = new List<HotkeyBinding?>(),
            HoldToRun = false,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // In memory only: inserted first so it sits at the top of the Explorer; never persisted while recording.
        _profile.Macros.Insert(0, draft);
        _recordingDraft = draft;
        _recordingElapsedMs = 0;
        _recordingRawEvents = 0;
        ClearEditHistory();

        ResetSearchSilently();
        RebuildLibrary(draft.Id);

        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Macro, draft));
        if (item is not null)
        {
            item.SetRecordingState(true);
            if (!ReferenceEquals(_selectedMacro, item))
            {
                ApplyFilter(draft.Id);
            }
        }

        RaiseRecordingComputed();
        _main.OnMacroSelectionChanged();
    }

    /// <summary>Live snapshot from the engine (~10 Hz): updates the draft, Explorer meta and timeline rows in place.</summary>
    public void HandleRecordingProgress(RecordingProgressEventArgs args)
    {
        if (args is null)
        {
            return;
        }

        EnsureRecordingDraft();
        if (_recordingDraft is null)
        {
            return;
        }

        _recordingElapsedMs = Math.Max(0, args.ElapsedMs);
        _recordingRawEvents = Math.Max(0, args.RawEventCount);

        var snapshot = args.Actions ?? Array.Empty<MacroAction>();
        var target = _recordingDraft.Actions;

        // Sync the draft actions in place so existing timeline rows keep their view-model instances.
        var common = Math.Min(target.Count, snapshot.Count);
        for (var i = 0; i < common; i++)
        {
            var source = snapshot[i];
            var dest = target[i];
            dest.Type = source.Type;
            dest.Code = source.Code;
            dest.ScanCode = source.ScanCode;
            dest.WheelDelta = source.WheelDelta;
            dest.DelayBeforeMs = source.DelayBeforeMs;
            dest.HoldMs = source.HoldMs;
        }

        while (target.Count > snapshot.Count)
        {
            target.RemoveAt(target.Count - 1);
        }

        for (var i = common; i < snapshot.Count; i++)
        {
            target.Add(snapshot[i].Clone());
        }

        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Macro, _recordingDraft));
        if (item is not null)
        {
            item.SetRecordingState(true);
            item.Refresh();
        }

        if (ReferenceEquals(_selectedMacro?.Macro, _recordingDraft))
        {
            // Add / remove the tail of the timeline view models in place, then refresh every row's live values.
            var selectionChanged = false;
            _suppressSelection = true;
            try
            {
                while (Actions.Count > target.Count)
                {
                    var removed = Actions[Actions.Count - 1];
                    Actions.RemoveAt(Actions.Count - 1);
                    if (_selectedActions.Remove(removed))
                    {
                        removed.SetSelectionState(false, false);
                        selectionChanged = true;
                    }

                    if (ReferenceEquals(_selectionAnchor, removed))
                    {
                        _selectionAnchor = null;
                    }

                    if (ReferenceEquals(_selectedAction, removed))
                    {
                        _selectedAction = null;
                        selectionChanged = true;
                    }
                }

                while (Actions.Count < target.Count)
                {
                    var index = Actions.Count;
                    Actions.Add(new MacroActionViewModel(this, target[index], index));
                }
            }
            finally
            {
                _suppressSelection = false;
            }

            if (selectionChanged)
            {
                // Undo last can shrink the draft (even back to zero actions): keep selection state consistent.
                var primary = _selectedAction is not null && Actions.Contains(_selectedAction) ? _selectedAction : null;
                ApplySelectionState(
                    primary is null ? Array.Empty<MacroActionViewModel>() : new[] { primary },
                    primary,
                    primary);
            }

            for (var i = 0; i < Actions.Count; i++)
            {
                Actions[i].RefreshFromAction();
            }

            RaiseSelectedComputed();
        }

        RaiseRecordingComputed();
        // Deliberately no MarkDirty / Save / ConfigureEngine / log per tick.
    }

    /// <summary>
    /// Finalises the same draft when the engine reports RecordingCompleted: empty => removed with a toast;
    /// non-empty => renamed uniquely, saved, logged, and kept selected with the Macro workspace armed.
    /// </summary>
    public void HandleRecordingCompleted(RecordingCompletedEventArgs args)
    {
        var actions = args.Actions ?? Array.Empty<MacroAction>();
        var draft = _recordingDraft;
        var isActiveProfile = ReferenceEquals(_profile, _main.ActiveProfile);

        _recordingDraft = null;
        _recordingElapsedMs = 0;
        _recordingRawEvents = 0;

        if (actions.Count == 0)
        {
            if (draft is not null)
            {
                var draftIndex = _profile.Macros.IndexOf(draft);
                if (draftIndex >= 0)
                {
                    _profile.Macros.RemoveAt(draftIndex);
                }

                if (isActiveProfile)
                {
                    var nextId = _profile.Macros.Count == 0
                        ? null
                        : _profile.Macros[Math.Clamp(draftIndex < 0 ? 0 : draftIndex, 0, _profile.Macros.Count - 1)].Id;
                    ResetSearchSilently();
                    RebuildLibrary(nextId);
                    _main.ConfigureEngine();
                    _main.FlushSave();
                }
            }

            _main.ShowToast(
                "Nothing recorded.",
                args.Reason == RecordingStopReason.Error ? ToastKind.Error : ToastKind.Info);
            _main.AppendLog(args.Reason == RecordingStopReason.Error ? "error" : "warn", "recording empty · nothing added");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (draft is null)
        {
            // Safety net: completion arrived without a draft (for example the Recording status was never observed).
            draft = new MacroDefinition
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = "Recording…",
                Type = MacroType.Recorded,
                PlaybackMode = MacroPlaybackMode.Once,
                RepeatCount = 1,
                PlaybackSpeed = 1.0,
                Trigger = null,
                AdditionalTriggers = new List<HotkeyBinding?>(),
                HoldToRun = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            _profile.Macros.Insert(0, draft);
        }

        draft.Actions = actions.Select(a => a.Clone()).ToList();
        draft.Name = UniqueNumberedName("Recording");
        draft.Type = MacroType.Recorded;
        draft.PlaybackMode = MacroPlaybackMode.Once;
        draft.RepeatCount = 1;
        draft.LoopGapMs = 0;
        draft.PlaybackSpeed = 1.0;
        draft.Trigger = null;
        draft.AdditionalTriggers = new List<HotkeyBinding?>();
        draft.HoldToRepeat = null;
        draft.HoldKey = null;
        draft.HoldToRun = false;
        draft.CreatedAt = now;
        draft.UpdatedAt = now;

        var durationText = MacroFormatting.FormatDuration(args.DurationMs);

        if (isActiveProfile)
        {
            ResetSearchSilently();
            RebuildLibrary(draft.Id);
            _main.ConfigureEngine();
            _main.MarkDirty(draft.Id);
            _main.SaveNow();
            _main.SaveSettingsNow();
        }
        else
        {
            _main.SaveProfileImmediate(_profile);
        }

        var message = args.Reason switch
        {
            RecordingStopReason.Limit =>
                $"Limit reached — saved '{draft.Name}' ({draft.Actions.Count} actions).",
            RecordingStopReason.Emergency =>
                $"Emergency stop — saved '{draft.Name}' ({draft.Actions.Count} actions).",
            RecordingStopReason.Error =>
                $"Error — saved '{draft.Name}' ({draft.Actions.Count} actions).",
            _ => $"Recorded '{draft.Name}' — {draft.Actions.Count} actions, {durationText}.",
        };
        var kind = args.Reason switch
        {
            RecordingStopReason.Error => ToastKind.Error,
            RecordingStopReason.Limit or RecordingStopReason.Emergency => ToastKind.Warning,
            _ => ToastKind.Success,
        };
        _main.ShowToast(message, kind);

        var logKind = args.Reason switch
        {
            RecordingStopReason.Error => "error",
            RecordingStopReason.Limit or RecordingStopReason.Emergency => "warn",
            _ => "done",
        };
        _main.AppendLog(logKind, $"recording finished · '{draft.Name}' · {draft.Actions.Count} actions · {durationText}");
    }

    // ------------------------------------------------------------------
    // Status updates
    // ------------------------------------------------------------------

    public void OnStatusChanged(EngineStatus status)
    {
        var previousActivity = _status.Activity;
        _status = status;
        UpdateActiveFlags();

        // Recording start / pre-roll start resets the timeline edit history (history is per live editing session).
        if (status.Activity == EngineActivity.CountdownRecording && previousActivity != EngineActivity.CountdownRecording)
        {
            EndKeyCapture();
            ClearEditHistory();
        }
        else if (status.Activity == EngineActivity.Recording && previousActivity != EngineActivity.Recording)
        {
            EndKeyCapture();
            ClearEditHistory();
        }

        if (IsSelectedPlaying && CapturingAction is not null)
        {
            EndKeyCapture();
        }

        OnPropertyChanged(nameof(IsSelectedPlaying));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(RecordHotkeyText));
        OnPropertyChanged(nameof(RecordHotkeyBound));
        RaisePlayComputed();
        RaiseRecordingComputed();

        foreach (var action in Actions)
        {
            action.RefreshEditState();
        }
    }

    private void RebuildActionsForSelected(bool selectFirst, int? selectIndex = null)
    {
        _suppressSelection = true;
        try
        {
            Actions.Clear();
            var macro = _selectedMacro?.Macro;
            if (macro is not null && macro.Type == MacroType.Recorded)
            {
                for (var i = 0; i < macro.Actions.Count; i++)
                {
                    Actions.Add(new MacroActionViewModel(this, macro.Actions[i], i));
                }
            }
        }
        finally
        {
            _suppressSelection = false;
        }

        MacroActionViewModel? primary = null;
        if (Actions.Count > 0)
        {
            if (selectIndex.HasValue)
            {
                primary = Actions[Math.Clamp(selectIndex.Value, 0, Actions.Count - 1)];
            }
            else if (selectFirst)
            {
                primary = Actions[0];
            }
        }

        ApplySelectionState(
            primary is null ? Array.Empty<MacroActionViewModel>() : new[] { primary },
            primary,
            primary);
    }

    private void RaiseRecordingComputed()
    {
        OnPropertyChanged(nameof(IsRecordingActive));
        OnPropertyChanged(nameof(IsRecordingCountdown));
        OnPropertyChanged(nameof(IsRecordingBannerVisible));
        OnPropertyChanged(nameof(IsRecordingSelected));
        OnPropertyChanged(nameof(IsRecordingEmpty));
        OnPropertyChanged(nameof(HasRecordingDraft));
        OnPropertyChanged(nameof(RecordButtonText));
        OnPropertyChanged(nameof(RecordButtonGlyph));
        OnPropertyChanged(nameof(RecordToolTip));
        OnPropertyChanged(nameof(RecordingBannerTitle));
        OnPropertyChanged(nameof(RecordingBannerText));
        OnPropertyChanged(nameof(RecordingStatusText));
        OnPropertyChanged(nameof(RecordingCountdownSecondsText));
        OnPropertyChanged(nameof(RecordingCountdownText));
        OnPropertyChanged(nameof(RecordingCountdownProgress));
        OnPropertyChanged(nameof(CanUndoLastRecordedAction));
        OnPropertyChanged(nameof(TimelineEmpty));
        OnPropertyChanged(nameof(HasActions));
        OnPropertyChanged(nameof(EditLockedNotice));
        OnPropertyChanged(nameof(CanEditSelected));
        OnPropertyChanged(nameof(InsertWaitEnabled));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        RaisePlayComputed();
    }

    private void UpdateActiveFlags()
    {
        var activity = _status.Activity;
        var detail = _status.Detail;
        var paused = _status.IsPaused;
        var trackable = activity is EngineActivity.RunningMacro or EngineActivity.HoldToRepeat or EngineActivity.HoldKey;
        foreach (var item in _items)
        {
            var playing = trackable && !string.IsNullOrEmpty(detail) && string.Equals(item.Name, detail, StringComparison.Ordinal);
            item.SetPlaying(playing, playing && paused);
        }
    }

    // ------------------------------------------------------------------
    // Selection reload
    // ------------------------------------------------------------------

    private void ReloadSelected(bool selectFirst = true, int? selectActionIndex = null)
    {
        EndKeyCapture();
        NotifyEditBoundary();

        _nameError = null;
        _descriptionError = null;
        _repeatCountError = null;
        _loopGapError = null;
        _playbackSpeedError = null;
        _holdIntervalError = null;
        _holdHoldError = null;

        var macro = _selectedMacro?.Macro;
        if (macro is null)
        {
            _nameText = string.Empty;
            _descriptionText = string.Empty;
            _repeatCountText = "1";
            _loopGapText = "0";
            _playbackSpeedText = "1";
            _holdIntervalText = "100";
            _holdHoldText = "40";
        }
        else
        {
            _nameText = macro.Name;
            _descriptionText = macro.Description ?? string.Empty;
            _repeatCountText = Math.Max(1, macro.RepeatCount).ToString(CultureInfo.CurrentCulture);
            _loopGapText = FormatNumber(macro.LoopGapMs);
            _playbackSpeedText = SafeSpeed(macro.PlaybackSpeed).ToString("0.##", CultureInfo.InvariantCulture);

            if (macro.Type == MacroType.HoldToRepeat)
            {
                var cfg = EnsureHoldConfig(macro);
                _holdIntervalText = FormatNumber(cfg.IntervalMs);
                _holdHoldText = FormatNumber(cfg.HoldMs);
            }
            else
            {
                if (macro.Type == MacroType.HoldKey)
                {
                    EnsureHoldKeyConfig(macro);
                }

                _holdIntervalText = "100";
                _holdHoldText = "40";
            }

            _holdKeyIsCapturingKey = false;
            macro.AdditionalTriggers ??= new List<HotkeyBinding?>();
        }

        RebuildActionsForSelected(selectFirst, selectActionIndex);
        RaiseAll();
        RelayCommand.Requery();

        // The engine's selected macro id (primary hotkey target) follows the selection.
        _main.OnMacroSelectionChanged();
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static double SafeSpeed(double speed) =>
        speed is >= MacroSpeedLimits.Min and <= MacroSpeedLimits.Max ? speed : 1.0;

    private static HoldToRepeatConfig EnsureHoldConfig(MacroDefinition macro) =>
        macro.HoldToRepeat ??= new HoldToRepeatConfig();

    private static HoldKeyConfig EnsureHoldKeyConfig(MacroDefinition macro) =>
        macro.HoldKey ??= new HoldKeyConfig();

    private string UniqueNumberedName(string prefix, AppProfile? profile = null)
    {
        var target = profile ?? _profile;
        for (var index = 1; index < 100_000; index++)
        {
            var candidate = $"{prefix} {index}";
            if (!target.Macros.Any(m => string.Equals(m.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return $"{prefix} {Guid.NewGuid():N}"[..Math.Min(MacroLimits.MaxNameLength, prefix.Length + 33)];
    }

    private static string UniqueName(AppProfile profile, string baseName)
    {
        var name = baseName.Trim();
        if (name.Length == 0)
        {
            name = "Macro";
        }

        if (name.Length > MacroLimits.MaxNameLength)
        {
            name = name[..MacroLimits.MaxNameLength].TrimEnd();
        }

        if (!profile.Macros.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return name;
        }

        var index = 2;
        while (true)
        {
            var suffix = $" ({index++})";
            var trimmed = name.Length + suffix.Length > MacroLimits.MaxNameLength
                ? name[..(MacroLimits.MaxNameLength - suffix.Length)].TrimEnd()
                : name;
            var candidate = trimmed + suffix;
            if (!profile.Macros.Any(m => string.Equals(m.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "macro" : cleaned;
    }

    private static string FormatNumber(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.0001
            ? Math.Round(value).ToString("0", CultureInfo.CurrentCulture)
            : value.ToString("0.###", CultureInfo.CurrentCulture);

    private static bool TryParseDouble(string? text, out double value)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            value = 0;
            return false;
        }

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
            || double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
