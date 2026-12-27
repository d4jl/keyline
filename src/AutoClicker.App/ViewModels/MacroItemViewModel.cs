using System.Collections.ObjectModel;
using System.Globalization;
using AutoClicker.App.Services;
using AutoClicker.Core.Models;
using AutoClicker.Input;
using Wpf.Ui.Controls;

namespace AutoClicker.App.ViewModels;

public static class MacroFormatting
{
    public static string FormatDuration(double ms)
    {
        if (double.IsNaN(ms) || double.IsInfinity(ms) || ms <= 0)
        {
            return "0 ms";
        }

        if (ms < 1000)
        {
            return $"{ms:0} ms";
        }

        if (ms < 60_000)
        {
            return $"{ms / 1000.0:0.##} s";
        }

        var span = TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
    }

    public static string FormatInterval(double ms) => ms >= 1000
        ? $"{ms / 1000.0:0.###} s"
        : $"{ms:0.##} ms";
}

/// <summary>Editable editor line for a single <see cref="MacroAction"/> in the timeline.</summary>
public sealed class MacroActionViewModel : ObservableObject
{
    private const double MaxDelayMs = 3_600_000;
    private const double MinHoldMs = 1;
    private const double MaxHoldMs = 60_000;

    private readonly MacroViewModel _owner;
    private readonly MacroAction _action;
    private readonly string _uid = Guid.NewGuid().ToString("N");
    private int _index;
    private string _delayText;
    private string _holdText;
    private string? _delayError;
    private string? _holdError;
    private string _fixedXText;
    private string _fixedYText;
    private string? _fixedPointError;
    private bool _isCapturingKey;
    private bool _isActionSelected;
    private bool _isPrimaryAction;

    public MacroActionViewModel(MacroViewModel owner, MacroAction action, int index)
    {
        _owner = owner;
        _action = action;
        _index = index;
        _delayText = FormatNumber(action.DelayBeforeMs);
        _holdText = FormatNumber(action.HoldMs);
        _fixedXText = action.HasFixedPoint ? action.FixedX.ToString(CultureInfo.CurrentCulture) : string.Empty;
        _fixedYText = action.HasFixedPoint ? action.FixedY.ToString(CultureInfo.CurrentCulture) : string.Empty;
        DeleteCommand = new RelayCommand(() => _owner.DeleteAction(this), () => CanEdit);
        DuplicateCommand = new RelayCommand(() => _owner.DuplicateAction(this), () => CanEdit);
        UseCurrentCursorCommand = new RelayCommand(() => _owner.CaptureFixedPointForAction(this), () => CanEdit && IsMousePress);
    }

    public RelayCommand DeleteCommand { get; }

    public RelayCommand DuplicateCommand { get; }

    public RelayCommand UseCurrentCursorCommand { get; }

    public MacroAction Action => _action;

    public MacroActionType Type => _action.Type;

    public bool IsPress => _action.IsPress;

    public bool IsKeyPress => _action.Type == MacroActionType.KeyPress;

    public bool IsKeyDown => _action.Type == MacroActionType.KeyDown;

    public bool IsKeyUp => _action.Type == MacroActionType.KeyUp;

    public bool IsKeyAction => _action.IsKeyAction;

    public bool IsMousePress => _action.Type == MacroActionType.MouseButtonPress;

    public bool IsMouseDown => _action.Type == MacroActionType.MouseButtonDown;

    public bool IsMouseUp => _action.Type == MacroActionType.MouseButtonUp;

    public bool IsMouseAction => _action.IsMouseAction;

    public bool IsWait => _action.Type == MacroActionType.Wait;

    public bool IsWheel => _action.Type == MacroActionType.MouseWheel;

    /// <summary>Zero-based index in the timeline (gutter shows index + 1).</summary>
    public int ActionIndex => _index;

    public string Number => (_index + 1).ToString("00", CultureInfo.CurrentCulture);

    public string Label => _action.Type switch
    {
        MacroActionType.KeyPress => "Key " + HotkeyDisplay.FormatKey(_action.Code),
        MacroActionType.KeyDown => "Key down " + HotkeyDisplay.FormatKey(_action.Code),
        MacroActionType.KeyUp => "Key up " + HotkeyDisplay.FormatKey(_action.Code),
        MacroActionType.MouseButtonPress => Enum.IsDefined(typeof(MouseButtonKind), _action.Code)
            ? HotkeyDisplay.FormatMouseButton((MouseButtonKind)_action.Code)
            : $"Mouse button {_action.Code}",
        MacroActionType.MouseButtonDown => "Down " + FormatMouseButton(_action.Code),
        MacroActionType.MouseButtonUp => "Up " + FormatMouseButton(_action.Code),
        MacroActionType.MouseWheel => _action.WheelDelta >= 0 ? "Wheel up" : "Wheel down",
        MacroActionType.Wait => "Wait",
        _ => "Action",
    };

    private static string FormatMouseButton(int code) => Enum.IsDefined(typeof(MouseButtonKind), code)
        ? HotkeyDisplay.FormatMouseButton((MouseButtonKind)code)
        : $"Mouse button {code}";

    /// <summary>True when this row is part of the timeline's current (possibly multi-row) selection.</summary>
    public bool IsActionSelected => _isActionSelected;

    /// <summary>True for the primary selected row (inline focus target and inspector anchor).</summary>
    public bool IsPrimaryAction => _isPrimaryAction;

    /// <summary>Accessible row description for UIA (line number, label, timing and selection state).</summary>
    public string AccessibleName
    {
        get
        {
            var kind = KindText.Length > 0 ? $" {KindText.ToLowerInvariant()}" : string.Empty;
            var timing = _action.Type switch
            {
                MacroActionType.Wait => $" wait {_action.DelayBeforeMs:0.##} milliseconds",
                MacroActionType.KeyPress or MacroActionType.MouseButtonPress =>
                    $" delay {_action.DelayBeforeMs:0.##} milliseconds, hold {_action.HoldMs:0.##} milliseconds",
                _ => $" delay {_action.DelayBeforeMs:0.##} milliseconds",
            };
            var selected = _isPrimaryAction ? ", selected" : _isActionSelected ? ", also selected" : string.Empty;
            return $"Action {_index + 1}: {Label}{kind},{timing}{selected}";
        }
    }

    internal void SetSelectionState(bool selected, bool primary)
    {
        if (_isActionSelected != selected)
        {
            _isActionSelected = selected;
            OnPropertyChanged(nameof(IsActionSelected));
            OnPropertyChanged(nameof(AccessibleName));
        }

        if (_isPrimaryAction != primary)
        {
            _isPrimaryAction = primary;
            OnPropertyChanged(nameof(IsPrimaryAction));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    public string KindText => _action.Type switch
    {
        MacroActionType.KeyPress => "Key press",
        MacroActionType.KeyDown => "Key down",
        MacroActionType.KeyUp => "Key up",
        MacroActionType.MouseButtonPress => "Mouse press",
        MacroActionType.MouseButtonDown => "Mouse down",
        MacroActionType.MouseButtonUp => "Mouse up",
        MacroActionType.MouseWheel => "Mouse wheel",
        MacroActionType.Wait => "Delay",
        _ => string.Empty,
    };

    public SymbolRegular Glyph => _action.Type switch
    {
        MacroActionType.KeyPress or MacroActionType.KeyDown or MacroActionType.KeyUp => SymbolRegular.Keyboard20,
        MacroActionType.MouseButtonPress or MacroActionType.MouseButtonDown or MacroActionType.MouseButtonUp => SymbolRegular.CursorHover20,
        MacroActionType.MouseWheel => SymbolRegular.ArrowUp20,
        MacroActionType.Wait => SymbolRegular.Clock20,
        _ => SymbolRegular.Circle20,
    };

    public string DelayLabel => IsWait ? "WAIT" : "DELAY";

    public bool CanEdit => _owner.CanEditSelected;

    // --- key capture (Timeline 2.0: edit key) ---

    public bool IsCapturingKey
    {
        get => _isCapturingKey;
        private set
        {
            if (Set(ref _isCapturingKey, value))
            {
                OnPropertyChanged(nameof(KeyFieldText));
            }
        }
    }

    /// <summary>Caption of the key field: key name, or "Press a key…" while capturing.</summary>
    public string KeyFieldText => IsCapturingKey
        ? "Press a key…"
        : _action.IsKeyAction
            ? HotkeyDisplay.FormatKey(_action.Code)
            : string.Empty;

    /// <summary>Two-way source for the inline mouse button selector (Left/Right/Middle/X1/X2).</summary>
    public int MouseButtonIndex
    {
        get
        {
            if (!_action.IsMouseAction)
            {
                return 0;
            }

            return _action.Code is >= (int)MouseButtonKind.Left and <= (int)MouseButtonKind.X2 ? _action.Code : 0;
        }
        set
        {
            if (!_action.IsMouseAction)
            {
                return;
            }

            if (value < 0 || value > (int)MouseButtonKind.X2)
            {
                return;
            }

            if (_action.Code == value)
            {
                return;
            }

            _owner.BeforeActionEdited(this);
            _action.Code = value;
            OnPropertyChanged(nameof(Label));
            OnPropertyChanged(nameof(KindText));
            OnPropertyChanged(nameof(AccessibleName));
            _owner.OnActionEdited(this);
        }
    }

    public void BeginKeyCapture()
    {
        if (!IsKeyAction || !CanEdit)
        {
            return;
        }

        IsCapturingKey = true;
    }

    public void CancelKeyCapture() => IsCapturingKey = false;

    /// <summary>Applies a captured Windows virtual-key code to a key action.</summary>
    public void ApplyCapturedKey(int virtualKey)
    {
        if (!IsKeyAction || virtualKey <= 0)
        {
            IsCapturingKey = false;
            return;
        }

        var scanCode = 0;
        try
        {
            scanCode = HotkeyFormatter.GetScanCode(virtualKey);
        }
        catch
        {
            scanCode = 0;
        }

        if (_action.Code != virtualKey || _action.ScanCode != scanCode)
        {
            _owner.BeforeActionEdited(this);
        }

        _action.Code = virtualKey;
        _action.ScanCode = scanCode;
        IsCapturingKey = false;
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(AccessibleName));
        _owner.OnActionEdited(this);
    }

    // --- inline numeric fields ---

    public string DelayText
    {
        get => _delayText;
        set
        {
            if (!Set(ref _delayText, value ?? string.Empty))
            {
                return;
            }

            var min = IsWait ? 1 : 0;
            if (TryParseNumber(_delayText, out var parsed) && parsed >= min && parsed <= MaxDelayMs)
            {
                _delayError = null;
                if (Math.Abs(_action.DelayBeforeMs - parsed) > 0.0001)
                {
                    _owner.BeforeActionEdited(this, "delay:" + _uid);
                    _action.DelayBeforeMs = parsed;
                    _owner.OnActionEdited(this);
                }
            }
            else
            {
                _delayError = $"Enter {min:0}–{MaxDelayMs:N0} ms.";
                _owner.OnActionEdited(this);
            }

            OnPropertyChanged(nameof(DelayError));
            OnPropertyChanged(nameof(HasDelayError));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    public string? DelayError => _delayError;

    public bool HasDelayError => !string.IsNullOrEmpty(_delayError);

    public string HoldText
    {
        get => _holdText;
        set
        {
            if (!Set(ref _holdText, value ?? string.Empty))
            {
                return;
            }

            if (TryParseNumber(_holdText, out var parsed) && parsed >= MinHoldMs && parsed <= MaxHoldMs)
            {
                _holdError = null;
                if (Math.Abs(_action.HoldMs - parsed) > 0.0001)
                {
                    _owner.BeforeActionEdited(this, "hold:" + _uid);
                    _action.HoldMs = parsed;
                    _owner.OnActionEdited(this);
                }
            }
            else
            {
                _holdError = $"Enter {MinHoldMs:0}–{MaxHoldMs:N0} ms.";
                _owner.OnActionEdited(this);
            }

            OnPropertyChanged(nameof(HoldError));
            OnPropertyChanged(nameof(HasHoldError));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    public string? HoldError => _holdError;

    public bool HasHoldError => !string.IsNullOrEmpty(_holdError);

    // --- optional fixed coordinates for mouse press actions ---

    public bool HasFixedPoint => _action.HasFixedPoint;

    public string FixedXText
    {
        get => _fixedXText;
        set
        {
            if (!Set(ref _fixedXText, value ?? string.Empty))
            {
                return;
            }

            UpdateFixedPointFromText();
        }
    }

    public string FixedYText
    {
        get => _fixedYText;
        set
        {
            if (!Set(ref _fixedYText, value ?? string.Empty))
            {
                return;
            }

            UpdateFixedPointFromText();
        }
    }

    public string? FixedPointError => _fixedPointError;

    public bool HasFixedPointError => !string.IsNullOrEmpty(_fixedPointError);

    private void UpdateFixedPointFromText()
    {
        if (!IsMousePress)
        {
            return;
        }

        var xText = _fixedXText.Trim();
        var yText = _fixedYText.Trim();
        if (xText.Length == 0 && yText.Length == 0)
        {
            if (_action.HasFixedPoint)
            {
                _owner.BeforeActionEdited(this, "fixedpoint:" + _uid);
                _action.HasFixedPoint = false;
                _action.FixedX = 0;
                _action.FixedY = 0;
                _owner.OnActionEdited(this);
            }

            _fixedPointError = null;
            OnPropertyChanged(nameof(HasFixedPoint));
            OnPropertyChanged(nameof(FixedPointError));
            OnPropertyChanged(nameof(HasFixedPointError));
            OnPropertyChanged(nameof(Label));
            OnPropertyChanged(nameof(AccessibleName));
            return;
        }

        if (int.TryParse(xText, NumberStyles.Integer, CultureInfo.CurrentCulture, out var x)
            && int.TryParse(yText, NumberStyles.Integer, CultureInfo.CurrentCulture, out var y)
            && x is >= -100_000 and <= 100_000
            && y is >= -100_000 and <= 100_000)
        {
            _fixedPointError = null;
            if (!_action.HasFixedPoint || _action.FixedX != x || _action.FixedY != y)
            {
                _owner.BeforeActionEdited(this, "fixedpoint:" + _uid);
                _action.HasFixedPoint = true;
                _action.FixedX = x;
                _action.FixedY = y;
                _owner.OnActionEdited(this);
            }
        }
        else
        {
            _fixedPointError = "Use -100,000 to 100,000, or leave both blank for cursor.";
            _owner.OnActionEdited(this);
        }

        OnPropertyChanged(nameof(HasFixedPoint));
        OnPropertyChanged(nameof(FixedPointError));
        OnPropertyChanged(nameof(HasFixedPointError));
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(AccessibleName));
    }

    internal void ApplyFixedPoint(int x, int y)
    {
        _action.HasFixedPoint = true;
        _action.FixedX = x;
        _action.FixedY = y;
        _fixedXText = x.ToString(CultureInfo.CurrentCulture);
        _fixedYText = y.ToString(CultureInfo.CurrentCulture);
        _fixedPointError = null;
        OnPropertyChanged(nameof(FixedXText));
        OnPropertyChanged(nameof(FixedYText));
        OnPropertyChanged(nameof(HasFixedPoint));
        OnPropertyChanged(nameof(FixedPointError));
        OnPropertyChanged(nameof(HasFixedPointError));
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(AccessibleName));
    }

    public bool HasError => HasDelayError || HasHoldError || HasFixedPointError;

    internal void SetIndex(int index)
    {
        _index = index;
        OnPropertyChanged(nameof(Number));
        OnPropertyChanged(nameof(ActionIndex));
        OnPropertyChanged(nameof(AccessibleName));
    }

    internal void RefreshEditState()
    {
        OnPropertyChanged(nameof(CanEdit));
        RelayCommand.Requery();
    }

    /// <summary>
    /// Live-recording refresh: pulls the latest delay / hold values from the underlying action snapshot without
    /// raising edit callbacks (no dirty marking or Configure while recording).
    /// </summary>
    internal void RefreshFromAction()
    {
        var delay = FormatNumber(_action.DelayBeforeMs);
        if (_delayText != delay)
        {
            _delayText = delay;
            OnPropertyChanged(nameof(DelayText));
        }

        var hold = FormatNumber(_action.HoldMs);
        if (_holdText != hold)
        {
            _holdText = hold;
            OnPropertyChanged(nameof(HoldText));
        }

        var fixedX = _action.HasFixedPoint ? _action.FixedX.ToString(CultureInfo.CurrentCulture) : string.Empty;
        var fixedY = _action.HasFixedPoint ? _action.FixedY.ToString(CultureInfo.CurrentCulture) : string.Empty;
        if (_fixedXText != fixedX)
        {
            _fixedXText = fixedX;
            OnPropertyChanged(nameof(FixedXText));
        }

        if (_fixedYText != fixedY)
        {
            _fixedYText = fixedY;
            OnPropertyChanged(nameof(FixedYText));
        }

        if (_fixedPointError is not null)
        {
            _fixedPointError = null;
            OnPropertyChanged(nameof(FixedPointError));
            OnPropertyChanged(nameof(HasFixedPointError));
        }

        if (_delayError is not null)
        {
            _delayError = null;
            OnPropertyChanged(nameof(DelayError));
            OnPropertyChanged(nameof(HasDelayError));
        }

        if (_holdError is not null)
        {
            _holdError = null;
            OnPropertyChanged(nameof(HoldError));
            OnPropertyChanged(nameof(HasHoldError));
        }

        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(IsPress));
        OnPropertyChanged(nameof(IsKeyPress));
        OnPropertyChanged(nameof(IsKeyDown));
        OnPropertyChanged(nameof(IsKeyUp));
        OnPropertyChanged(nameof(IsKeyAction));
        OnPropertyChanged(nameof(IsMousePress));
        OnPropertyChanged(nameof(IsMouseDown));
        OnPropertyChanged(nameof(IsMouseUp));
        OnPropertyChanged(nameof(IsMouseAction));
        OnPropertyChanged(nameof(IsWait));
        OnPropertyChanged(nameof(IsWheel));
        OnPropertyChanged(nameof(DelayLabel));
        OnPropertyChanged(nameof(KeyFieldText));
        OnPropertyChanged(nameof(MouseButtonIndex));
        OnPropertyChanged(nameof(HasFixedPoint));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(AccessibleName));
        RefreshEditState();
    }

    private static string FormatNumber(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.0001
            ? Math.Round(value).ToString("0", CultureInfo.CurrentCulture)
            : value.ToString("0.##", CultureInfo.CurrentCulture);

    private static bool TryParseNumber(string? text, out double value)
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

/// <summary>One trigger slot in the macro Inspector (primary or additional).</summary>
public sealed class MacroTriggerSlotViewModel
{
    public MacroTriggerSlotViewModel(MacroItemViewModel item, int index, HotkeySlotViewModel slot)
    {
        Item = item;
        Index = index;
        Slot = slot;
        RemoveCommand = new RelayCommand(() => item.Owner.RemoveTrigger(item, index), () => item.Owner.CanEditSelected);
        ClearCommand = new RelayCommand(() => item.Owner.TrySetTriggerAt(item, index, null), () => item.Owner.CanEditSelected);
    }

    public MacroItemViewModel Item { get; }

    public int Index { get; }

    public HotkeySlotViewModel Slot { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand ClearCommand { get; }

    public bool CanRemove => Index > 0;

    public string Title => Index == 0 ? "Trigger hotkey" : $"Additional trigger {Index + 1}";

    public string RemoveToolTip => Index == 0 ? "Clear trigger" : "Remove trigger";
}

/// <summary>Compact row model for one macro in the Explorer.</summary>
public sealed class MacroItemViewModel : ObservableObject
{
    private readonly MacroViewModel _owner;
    private bool _isPlaying;
    private bool _isPaused;
    private bool _isRecordingDraft;
    private string _triggerDescription;

    public MacroItemViewModel(MacroViewModel owner, MacroDefinition macro)
    {
        _owner = owner;
        Macro = macro;
        _triggerDescription = BuildTriggerDescription(macro);
        RebuildTriggerSlots();
    }

    internal MacroViewModel Owner => _owner;

    private static string BuildTriggerDescription(MacroDefinition macro)
    {
        if (macro.Type == MacroType.HoldToRepeat)
        {
            return MacroModeText.HoldDescription;
        }

        if (macro.Type == MacroType.HoldKey)
        {
            return MacroModeText.HoldKeyDescription;
        }

        return macro.HoldToRun
            ? "Hold to run; releasing finishes the pass."
            : "Tap to play or stop.";
    }

    public MacroDefinition Macro { get; }

    public ObservableCollection<MacroTriggerSlotViewModel> TriggerSlots { get; } = new();

    public HotkeySlotViewModel TriggerSlot => TriggerSlots[0].Slot;

    internal void RebuildTriggerSlots()
    {
        TriggerSlots.Clear();
        var description = _triggerDescription;
        for (var index = 0; index <= (Macro.AdditionalTriggers?.Count ?? 0); index++)
        {
            var slotIndex = index;
            var slot = new HotkeySlotViewModel(
                slotIndex == 0 ? "Trigger hotkey" : $"Trigger hotkey {slotIndex + 1}",
                description,
                allowClear: true,
                () => slotIndex == 0
                    ? Macro.Trigger
                    : (Macro.AdditionalTriggers is not null && slotIndex - 1 < Macro.AdditionalTriggers.Count
                        ? Macro.AdditionalTriggers[slotIndex - 1]
                        : null),
                candidate => _owner.TrySetTriggerAt(this, slotIndex, candidate));
            TriggerSlots.Add(new MacroTriggerSlotViewModel(this, slotIndex, slot));
        }

        OnPropertyChanged(nameof(TriggerSlot));
    }

    public string Name => Macro.Name;

    public bool IsRecorded => Macro.Type == MacroType.Recorded;

    public bool IsHoldToRepeat => Macro.Type == MacroType.HoldToRepeat;

    public bool IsHoldKey => Macro.Type == MacroType.HoldKey;

    public string TypeText => Macro.Type switch
    {
        MacroType.HoldToRepeat => "Hold-to-Repeat",
        MacroType.HoldKey => "Hold Key",
        _ => "Recorded",
    };

    public SymbolRegular Glyph => Macro.Type switch
    {
        MacroType.HoldToRepeat => SymbolRegular.ArrowRepeatAll20,
        MacroType.HoldKey => SymbolRegular.Keyboard20,
        _ => SymbolRegular.Code24,
    };

    public string ActionCountText => Macro.Type == MacroType.HoldKey
        ? "Hold key"
        : Macro.Actions.Count == 1 ? "1 action" : $"{Macro.Actions.Count} actions";

    public string DurationText => MacroFormatting.FormatDuration(Macro.Actions.Sum(a => a.ExecutionDurationMs));

    /// <summary>Second line in the Explorer row: mono meta such as "3 actions · 1.2 s" or "100 ms · 40 ms · Hold".</summary>
    public string MetaText
    {
        get
        {
            if (IsRecordingDraft)
            {
                // The red REC chip already identifies the live draft, so keep the meta to just the action count.
                return ActionCountText;
            }

            if (IsHoldToRepeat)
            {
                var config = Macro.HoldToRepeat;
                return $"{MacroFormatting.FormatInterval(config?.IntervalMs ?? 100)} · {MacroFormatting.FormatInterval(config?.HoldMs ?? 40)} · Hold";
            }

            if (IsHoldKey)
            {
                var target = Macro.HoldKey is null
                    ? "—"
                    : HotkeyDisplay.FormatInputTarget(Macro.HoldKey.TargetKind, Macro.HoldKey.Code);
                return $"{target} · Hold";
            }

            var speed = Macro.PlaybackSpeed is >= MacroSpeedLimits.Min and <= MacroSpeedLimits.Max ? Macro.PlaybackSpeed : 1.0;
            var onePass = Macro.Actions.Sum(a => a.ExecutionDurationMs) / speed;
            var meta = $"{ActionCountText} · {MacroFormatting.FormatDuration(onePass)}";
            return Macro.HoldToRun ? meta + " · Hold run" : meta;
        }
    }

    public string TriggerText
    {
        get
        {
            var triggers = Macro.AllTriggers().ToList();
            if (triggers.Count == 0)
            {
                return "No trigger";
            }

            var text = HotkeyDisplay.Format(triggers[0]);
            return triggers.Count > 1 ? $"{text} +{triggers.Count - 1}" : text;
        }
    }

    public bool TriggerBound => Macro.AllTriggers().Any();

    public bool NoTriggerVisible => !TriggerBound;

    /// <summary>True while this row is the in-memory live draft of the recording in progress.</summary>
    public bool IsRecordingDraft
    {
        get => _isRecordingDraft;
        private set
        {
            if (Set(ref _isRecordingDraft, value))
            {
                OnPropertyChanged(nameof(ShowRecIndicator));
                OnPropertyChanged(nameof(ShowTriggerChip));
                OnPropertyChanged(nameof(ShowNoTrigger));
                OnPropertyChanged(nameof(MetaText));
            }
        }
    }

    /// <summary>Red REC indicator replacing the trigger chip / "No trigger" text while recording.</summary>
    public bool ShowRecIndicator => IsRecordingDraft;

    /// <summary>Trigger chip is shown only when idle; while playing or recording the row shows a state indicator instead.</summary>
    public bool ShowTriggerChip => TriggerBound && !IsPlaying && !IsRecordingDraft;

    /// <summary>"No trigger" text is shown only when idle and the macro has no trigger.</summary>
    public bool ShowNoTrigger => !TriggerBound && !IsPlaying && !IsRecordingDraft;

    public string PlaybackText
    {
        get
        {
            if (IsHoldToRepeat)
            {
                return "Hold";
            }

            if (IsHoldKey)
            {
                return "Hold";
            }

            return Macro.PlaybackMode switch
            {
                MacroPlaybackMode.Once => "Once",
                MacroPlaybackMode.RepeatCount => $"×{Macro.RepeatCount}",
                MacroPlaybackMode.LoopUntilStopped => "Loop",
                _ => "Once",
            };
        }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (Set(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(ShowTriggerChip));
                OnPropertyChanged(nameof(ShowNoTrigger));
            }
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (Set(ref _isPaused, value))
            {
                OnPropertyChanged(nameof(PlayingText));
            }
        }
    }

    public string PlayingText => IsPaused ? "Paused" : "Playing";

    public void Refresh()
    {
        UpdateTriggerDescription();
        RaiseAll();
    }

    internal void SetPlaying(bool playing, bool paused)
    {
        IsPlaying = playing;
        IsPaused = playing && paused;
    }

    internal void SetRecordingState(bool recording)
    {
        IsRecordingDraft = recording;
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(ActionCountText));
        OnPropertyChanged(nameof(IsRecorded));
        OnPropertyChanged(nameof(IsHoldToRepeat));
        OnPropertyChanged(nameof(IsHoldKey));
    }

    private void UpdateTriggerDescription()
    {
        var next = BuildTriggerDescription(Macro);
        if (_triggerDescription != next)
        {
            _triggerDescription = next;
            foreach (var slot in TriggerSlots)
            {
                slot.Slot.SetDescription(next);
            }
        }
    }

    public void RefreshTrigger()
    {
        foreach (var slot in TriggerSlots)
        {
            slot.Slot.Refresh();
        }
    }
}

internal static class MacroModeText
{
    public const string HoldDescription = "Hold to repeat the target.";
    public const string HoldKeyDescription = "Hold to press and hold the target.";
}
