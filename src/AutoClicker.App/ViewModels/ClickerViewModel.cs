using System.Collections.ObjectModel;
using System.Globalization;
using AutoClicker.App.Services;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Core.Services;
using AutoClicker.Input;
using Wpf.Ui.Controls;

namespace AutoClicker.App.ViewModels;

/// <summary>
/// Adapter over the active profile's <see cref="ClickerConfig"/> with validation, live status,
/// CPS telemetry (now / average / peak + sparkline samples) and Monitor ring projections.
/// </summary>
public sealed class ClickerViewModel : ObservableObject
{
    private const long MaxIntervalMs = 24L * 60 * 60 * 1000;
    private readonly MainViewModel _main;
    private readonly AppProfile _profile;
    private readonly ClickerConfig _config;
    private EngineStatus _status;

    private string _hoursText;
    private string _minutesText;
    private string _secondsText;
    private string _millisText;
    private string? _intervalError;
    private double _intervalMs;

    private string _repeatCountText;
    private string _repeatDurationText;
    private string? _repeatCountError;
    private string? _repeatDurationError;

    private string _startDelayText;
    private string? _startDelayError;

    private string _holdMsText;
    private string? _holdMsError;
    private string _multiClickGapText;
    private string? _multiClickGapError;

    private string? _engineValidationError;
    private bool _hideStaleIdleCounts;
    private bool _isCapturingKey;

    // Telemetry for the current / last clicker run.
    private long _telemetryClicks;
    private double _telemetryElapsedMs;
    private double _lastSampleElapsedMs;
    private long _lastSampleClicks;
    private readonly Queue<(double ElapsedMs, long Clicks)> _peakWindow = new();
    private const int PeakWindowSamples = 5;
    private double _peakCps;
    private double? _nowCps;
    private double? _avgCps;

    public ClickerViewModel(MainViewModel main, AppProfile profile)
    {
        _main = main;
        _profile = profile;
        _config = profile.Clicker;
        _status = main.Status;
        _hideStaleIdleCounts = _status.Activity == EngineActivity.Idle && (_status.ClickCount > 0 || _status.ElapsedMs > 0);

        var rounded = (long)Math.Clamp(Math.Round(_config.IntervalMs), 1, MaxIntervalMs);
        if (Math.Abs(_config.IntervalMs - rounded) > 0.0001)
        {
            _config.IntervalMs = rounded;
        }

        _intervalMs = rounded;
        _hoursText = (rounded / 3_600_000).ToString(CultureInfo.CurrentCulture);
        _minutesText = (rounded / 60_000 % 60).ToString(CultureInfo.CurrentCulture);
        _secondsText = (rounded / 1000 % 60).ToString(CultureInfo.CurrentCulture);
        _millisText = (rounded % 1000).ToString(CultureInfo.CurrentCulture);

        _repeatCountText = _config.RepeatCount.ToString(CultureInfo.CurrentCulture);
        _repeatDurationText = _config.RepeatDurationSeconds.ToString("0.###", CultureInfo.CurrentCulture);
        _startDelayText = _config.StartDelaySeconds.ToString(CultureInfo.CurrentCulture);
        _holdMsText = FormatNumber(_config.HoldMs);
        _multiClickGapText = FormatNumber(_config.MultiClickGapMs);

        ToggleCommand = new RelayCommand(() => _main.StartClickerFromUi());
        PauseCommand = new RelayCommand(() => _main.TogglePauseFromUi(), () => PauseButtonEnabled);
        UseCurrentCursorCommand = new RelayCommand(UseCurrentCursor);
    }

    public RelayCommand ToggleCommand { get; }

    public RelayCommand PauseCommand { get; }

    public RelayCommand UseCurrentCursorCommand { get; }

    // ------------------------------------------------------------------
    // Target: mouse clicker vs keyboard presser
    // ------------------------------------------------------------------

    public bool IsMouseTarget
    {
        get => _config.TargetKind == ClickerTargetKind.MouseButton;
        set { if (value) SetTargetKind(ClickerTargetKind.MouseButton); }
    }

    public bool IsKeyTarget
    {
        get => _config.TargetKind == ClickerTargetKind.Key;
        set { if (value) SetTargetKind(ClickerTargetKind.Key); }
    }

    private void SetTargetKind(ClickerTargetKind kind)
    {
        if (_config.TargetKind == kind)
        {
            return;
        }

        _config.TargetKind = kind;
        if (kind == ClickerTargetKind.Key && _config.HoldMs <= 0)
        {
            _config.HoldMs = 40;
            _holdMsText = FormatNumber(_config.HoldMs);
            OnPropertyChanged(nameof(HoldMsText));
        }

        _engineValidationError = null;
        OnPropertyChanged(nameof(IsMouseTarget));
        OnPropertyChanged(nameof(IsKeyTarget));
        OnPropertyChanged(nameof(PrimaryButtonText));
        OnPropertyChanged(nameof(CpsText));
        OnPropertyChanged(nameof(FixedPointError));
        OnEdited();
        NotifyValidation();
    }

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

    public string KeyFieldText => IsCapturingKey
        ? "Press a key…"
        : HotkeyDisplay.FormatKey(_config.KeyCode);

    public void BeginKeyCapture()
    {
        if (!IsKeyTarget)
        {
            return;
        }

        IsCapturingKey = true;
    }

    public void CancelKeyCapture() => IsCapturingKey = false;

    public void ApplyCapturedKey(int virtualKey)
    {
        if (!IsKeyTarget || virtualKey <= 0)
        {
            IsCapturingKey = false;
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

        _config.KeyCode = virtualKey;
        _config.KeyScanCode = scanCode;
        _isCapturingKey = false;
        _engineValidationError = null;
        OnPropertyChanged(nameof(IsCapturingKey));
        OnPropertyChanged(nameof(KeyFieldText));
        OnEdited();
        NotifyValidation();
    }

    // ------------------------------------------------------------------
    // Interval
    // ------------------------------------------------------------------

    public string HoursText
    {
        get => _hoursText;
        set
        {
            if (Set(ref _hoursText, value ?? string.Empty))
            {
                UpdateInterval();
            }
        }
    }

    public string MinutesText
    {
        get => _minutesText;
        set
        {
            if (Set(ref _minutesText, value ?? string.Empty))
            {
                UpdateInterval();
            }
        }
    }

    public string SecondsText
    {
        get => _secondsText;
        set
        {
            if (Set(ref _secondsText, value ?? string.Empty))
            {
                UpdateInterval();
            }
        }
    }

    public string MillisText
    {
        get => _millisText;
        set
        {
            if (Set(ref _millisText, value ?? string.Empty))
            {
                UpdateInterval();
            }
        }
    }

    public string? IntervalError
    {
        get => _intervalError;
        private set
        {
            if (Set(ref _intervalError, value))
            {
                OnPropertyChanged(nameof(HasIntervalError));
            }
        }
    }

    public bool HasIntervalError => !string.IsNullOrEmpty(_intervalError);

    public bool IsBestEffort => _intervalError is null && _intervalMs >= 1 && _intervalMs < 20;

    public string? IntervalWarning => IsBestEffort ? "Best-effort timing below 20 ms." : null;

    public string CpsText
    {
        get
        {
            if (_intervalError is not null || _intervalMs <= 0)
            {
                return "—";
            }

            var cps = 1000.0 / _intervalMs;
            return cps >= 100 ? cps.ToString("0", CultureInfo.CurrentCulture) : cps.ToString("0.0", CultureInfo.CurrentCulture);
        }
    }

    private void UpdateInterval()
    {
        string? error = null;
        var okH = TryParseInt(_hoursText, out var h);
        var okM = TryParseInt(_minutesText, out var m);
        var okS = TryParseInt(_secondsText, out var s);
        var okMs = TryParseInt(_millisText, out var ms);

        if (!okH || !okM || !okS || !okMs)
        {
            error = "Use whole numbers: hours 0–24, minutes and seconds 0–59, milliseconds 0–999.";
        }
        else if (h < 0 || m < 0 || s < 0 || ms < 0)
        {
            error = "Interval parts can't be negative.";
        }
        else if (h > 24 || m > 59 || s > 59 || ms > 999)
        {
            error = "Use hours 0–24, minutes and seconds 0–59, milliseconds 0–999.";
        }
        else
        {
            var total = ((h * 3600L + m * 60L + s) * 1000L) + ms;
            if (total > MaxIntervalMs)
            {
                error = "The maximum interval is 24 hours.";
            }
            else if (total < 1)
            {
                error = "The interval must be at least 1 ms.";
            }
            else
            {
                _intervalMs = total;
                _config.IntervalMs = total;
                _engineValidationError = null;
                OnEdited();
            }
        }

        IntervalError = error;
        OnPropertyChanged(nameof(IsBestEffort));
        OnPropertyChanged(nameof(IntervalWarning));
        OnPropertyChanged(nameof(CpsText));
        NotifyValidation();
    }

    // ------------------------------------------------------------------
    // Mouse button / click type
    // ------------------------------------------------------------------

    public bool IsLeft
    {
        get => _config.MouseButton == MouseButtonKind.Left;
        set { if (value) SetMouseButton(MouseButtonKind.Left); }
    }

    public bool IsRight
    {
        get => _config.MouseButton == MouseButtonKind.Right;
        set { if (value) SetMouseButton(MouseButtonKind.Right); }
    }

    public bool IsMiddle
    {
        get => _config.MouseButton == MouseButtonKind.Middle;
        set { if (value) SetMouseButton(MouseButtonKind.Middle); }
    }

    public bool IsX1
    {
        get => _config.MouseButton == MouseButtonKind.X1;
        set { if (value) SetMouseButton(MouseButtonKind.X1); }
    }

    public bool IsX2
    {
        get => _config.MouseButton == MouseButtonKind.X2;
        set { if (value) SetMouseButton(MouseButtonKind.X2); }
    }

    private void SetMouseButton(MouseButtonKind button)
    {
        if (_config.MouseButton == button)
        {
            return;
        }

        _config.MouseButton = button;
        _engineValidationError = null;
        OnPropertyChanged(nameof(IsLeft));
        OnPropertyChanged(nameof(IsRight));
        OnPropertyChanged(nameof(IsMiddle));
        OnPropertyChanged(nameof(IsX1));
        OnPropertyChanged(nameof(IsX2));
        OnEdited();
    }

    public bool IsSingle
    {
        get => _config.ClickType == ClickType.Single;
        set { if (value) SetClickType(ClickType.Single); }
    }

    public bool IsDouble
    {
        get => _config.ClickType == ClickType.Double;
        set { if (value) SetClickType(ClickType.Double); }
    }

    public bool IsTriple
    {
        get => _config.ClickType == ClickType.Triple;
        set { if (value) SetClickType(ClickType.Triple); }
    }

    private void SetClickType(ClickType type)
    {
        if (_config.ClickType == type)
        {
            return;
        }

        _config.ClickType = type;
        OnPropertyChanged(nameof(IsSingle));
        OnPropertyChanged(nameof(IsDouble));
        OnPropertyChanged(nameof(IsTriple));
        OnEdited();
    }

    // ------------------------------------------------------------------
    // Click tuning: button hold + multi-click gap
    // ------------------------------------------------------------------

    public string HoldMsText
    {
        get => _holdMsText;
        set
        {
            if (!Set(ref _holdMsText, value ?? string.Empty))
            {
                return;
            }

            if (TryParseDouble(_holdMsText, out var hold) && hold >= ClickerLimits.MinHoldMs && hold <= ClickerLimits.MaxHoldMs)
            {
                _holdMsError = null;
                if (Math.Abs(_config.HoldMs - hold) > 0.0001)
                {
                    _config.HoldMs = hold;
                    _engineValidationError = null;
                    OnEdited();
                }
            }
            else
            {
                _holdMsError = "Enter 0–60,000 ms (0 = instant tap).";
            }

            OnPropertyChanged(nameof(HoldMsError));
            OnPropertyChanged(nameof(HasHoldMsError));
            NotifyValidation();
        }
    }

    public string? HoldMsError => _holdMsError;

    public bool HasHoldMsError => !string.IsNullOrEmpty(_holdMsError);

    public string MultiClickGapText
    {
        get => _multiClickGapText;
        set
        {
            if (!Set(ref _multiClickGapText, value ?? string.Empty))
            {
                return;
            }

            if (TryParseDouble(_multiClickGapText, out var gap) && gap >= ClickerLimits.MinMultiClickGapMs && gap <= ClickerLimits.MaxMultiClickGapMs)
            {
                _multiClickGapError = null;
                if (Math.Abs(_config.MultiClickGapMs - gap) > 0.0001)
                {
                    _config.MultiClickGapMs = gap;
                    _engineValidationError = null;
                    OnEdited();
                }
            }
            else
            {
                _multiClickGapError = "Enter 0–5,000 ms.";
            }

            OnPropertyChanged(nameof(MultiClickGapError));
            OnPropertyChanged(nameof(HasMultiClickGapError));
            NotifyValidation();
        }
    }

    public string? MultiClickGapError => _multiClickGapError;

    public bool HasMultiClickGapError => !string.IsNullOrEmpty(_multiClickGapError);

    // ------------------------------------------------------------------
    // Repeat
    // ------------------------------------------------------------------

    public bool IsRepeatUntilStopped
    {
        get => _config.RepeatMode == RepeatMode.UntilStopped;
        set { if (value) SetRepeatMode(RepeatMode.UntilStopped); }
    }

    public bool IsRepeatCount
    {
        get => _config.RepeatMode == RepeatMode.FixedCount;
        set { if (value) SetRepeatMode(RepeatMode.FixedCount); }
    }

    public bool IsRepeatDuration
    {
        get => _config.RepeatMode == RepeatMode.FixedDuration;
        set { if (value) SetRepeatMode(RepeatMode.FixedDuration); }
    }

    private void SetRepeatMode(RepeatMode mode)
    {
        if (_config.RepeatMode == mode)
        {
            return;
        }

        _config.RepeatMode = mode;
        OnPropertyChanged(nameof(IsRepeatUntilStopped));
        OnPropertyChanged(nameof(IsRepeatCount));
        OnPropertyChanged(nameof(IsRepeatDuration));
        OnEdited();
        NotifyValidation();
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

            if (TryParseInt(_repeatCountText, out var count) && count is >= 1 and <= 1_000_000)
            {
                _repeatCountError = null;
                _config.RepeatCount = count;
                _engineValidationError = null;
                OnEdited();
            }
            else
            {
                _repeatCountError = "Enter a whole number from 1 to 1,000,000.";
            }

            OnPropertyChanged(nameof(RepeatCountError));
            OnPropertyChanged(nameof(HasRepeatCountError));
            NotifyValidation();
        }
    }

    public string? RepeatCountError => _repeatCountError;

    public bool HasRepeatCountError => !string.IsNullOrEmpty(_repeatCountError);

    public string RepeatDurationText
    {
        get => _repeatDurationText;
        set
        {
            if (!Set(ref _repeatDurationText, value ?? string.Empty))
            {
                return;
            }

            if (TryParseDouble(_repeatDurationText, out var seconds) && seconds is >= 0.1 and <= 86_400)
            {
                _repeatDurationError = null;
                _config.RepeatDurationSeconds = seconds;
                _engineValidationError = null;
                OnEdited();
            }
            else
            {
                _repeatDurationError = "Enter a duration from 0.1 to 86400 seconds.";
            }

            OnPropertyChanged(nameof(RepeatDurationError));
            OnPropertyChanged(nameof(HasRepeatDurationError));
            NotifyValidation();
        }
    }

    public string? RepeatDurationError => _repeatDurationError;

    public bool HasRepeatDurationError => !string.IsNullOrEmpty(_repeatDurationError);

    // ------------------------------------------------------------------
    // Position
    // ------------------------------------------------------------------

    public bool IsFollowCursor
    {
        get => _config.PositionMode == PositionMode.FollowCursor;
        set { if (value) SetPositionMode(PositionMode.FollowCursor); }
    }

    public bool IsFixedPoint
    {
        get => _config.PositionMode == PositionMode.FixedPoint;
        set { if (value) SetPositionMode(PositionMode.FixedPoint); }
    }

    private void SetPositionMode(PositionMode mode)
    {
        if (_config.PositionMode == mode)
        {
            return;
        }

        _config.PositionMode = mode;
        OnPropertyChanged(nameof(IsFollowCursor));
        OnPropertyChanged(nameof(IsFixedPoint));
        _engineValidationError = null;
        OnEdited();
        NotifyValidation();
    }

    public bool HasFixedPoint => _config.HasFixedPoint;

    public string FixedXText => _config.HasFixedPoint ? _config.FixedX.ToString(CultureInfo.CurrentCulture) : "—";

    public string FixedYText => _config.HasFixedPoint ? _config.FixedY.ToString(CultureInfo.CurrentCulture) : "—";

    public string? FixedPointError => IsFixedPoint && IsMouseTarget && !_config.HasFixedPoint
        ? "No fixed point set."
        : null;

    public string CaptureHotkeyText => HotkeyDisplay.Format(_profile.CapturePointHotkey);

    public bool CaptureHotkeyBound => _profile.CapturePointHotkey is not null;

    private void UseCurrentCursor()
    {
        try
        {
            var point = _main.Engine.GetCursorPosition();
            SetFixedPoint(point.X, point.Y);
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't read the cursor position: " + ex.Message, ToastKind.Error);
        }
    }

    public void ApplyPickedFixedPoint(int x, int y) => SetFixedPoint(x, y);

    private void SetFixedPoint(int x, int y)
    {
        _config.FixedX = x;
        _config.FixedY = y;
        _config.HasFixedPoint = true;
        _config.PositionMode = PositionMode.FixedPoint;
        _engineValidationError = null;
        OnFixedPointCaptured(x, y);
        _main.ConfigureEngine();
        _main.MarkDirty();
        _main.SaveNow();
        _main.ShowToast($"Fixed point set to {x}, {y}", ToastKind.Success);
        _main.AppendLog("info", $"fixed point · {x}, {y}");
    }

    /// <summary>Called when the engine reports a captured point (F5 hotkey) for the active profile.</summary>
    public void OnFixedPointCaptured(int x, int y)
    {
        OnPropertyChanged(nameof(HasFixedPoint));
        OnPropertyChanged(nameof(FixedXText));
        OnPropertyChanged(nameof(FixedYText));
        OnPropertyChanged(nameof(IsFollowCursor));
        OnPropertyChanged(nameof(IsFixedPoint));
        NotifyValidation();
    }

    // ------------------------------------------------------------------
    // Activation & timing
    // ------------------------------------------------------------------

    public bool IsActivationToggle
    {
        get => _config.ActivationMode == ClickerActivationMode.Toggle;
        set { if (value) SetActivationMode(ClickerActivationMode.Toggle); }
    }

    public bool IsActivationHold
    {
        get => _config.ActivationMode == ClickerActivationMode.Hold;
        set { if (value) SetActivationMode(ClickerActivationMode.Hold); }
    }

    private void SetActivationMode(ClickerActivationMode mode)
    {
        if (_config.ActivationMode == mode)
        {
            return;
        }

        _config.ActivationMode = mode;
        OnPropertyChanged(nameof(IsActivationToggle));
        OnPropertyChanged(nameof(IsActivationHold));
        OnPropertyChanged(nameof(HoldHintText));
        OnPropertyChanged(nameof(ShowHoldHint));
        _engineValidationError = null;
        OnEdited();
        NotifyValidation();
    }

    public bool ShowHoldHint => IsActivationHold && _profile.StartStopClickerHotkey is null;

    public string HoldHintText => "No primary hotkey bound. Assign one in Settings.";

    public string StartDelayText
    {
        get => _startDelayText;
        set
        {
            if (!Set(ref _startDelayText, value ?? string.Empty))
            {
                return;
            }

            if (TryParseInt(_startDelayText, out var delay) && delay is >= 0 and <= 3600)
            {
                _startDelayError = null;
                _config.StartDelaySeconds = delay;
                _engineValidationError = null;
                OnEdited();
            }
            else
            {
                _startDelayError = "Enter a whole number from 0 to 3600 seconds.";
            }

            OnPropertyChanged(nameof(StartDelayError));
            OnPropertyChanged(nameof(HasStartDelayError));
            NotifyValidation();
        }
    }

    public string? StartDelayError => _startDelayError;

    public bool HasStartDelayError => !string.IsNullOrEmpty(_startDelayError);

    // ------------------------------------------------------------------
    // Validation
    // ------------------------------------------------------------------

    public string? ValidationSummary
    {
        get
        {
            if (_intervalError is not null) return _intervalError;
            if (IsRepeatCount && _repeatCountError is not null) return _repeatCountError;
            if (IsRepeatDuration && _repeatDurationError is not null) return _repeatDurationError;
            if (_holdMsError is not null) return _holdMsError;
            if (_multiClickGapError is not null) return _multiClickGapError;
            if (_startDelayError is not null) return _startDelayError;
            if (FixedPointError is not null) return FixedPointError;
            if (_engineValidationError is not null) return _engineValidationError;
            return null;
        }
    }

    public bool HasValidationError => ValidationSummary is not null;

    public bool CanStart => ValidationSummary is null;

    public void ShowEngineError(string message)
    {
        _engineValidationError = message;
        NotifyValidation();
    }

    private void NotifyValidation()
    {
        OnPropertyChanged(nameof(FixedPointError));
        OnPropertyChanged(nameof(ValidationSummary));
        OnPropertyChanged(nameof(HasValidationError));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartButtonEnabled));
        OnPropertyChanged(nameof(HasErrors));
    }

    public bool HasErrors => HasValidationError;

    private void OnEdited()
    {
        _main.ConfigureEngine();
        _main.MarkDirty();
        NotifyValidation();
    }

    // ------------------------------------------------------------------
    // Status / live values
    // ------------------------------------------------------------------

    public bool IsClickerActive => _status.Activity is EngineActivity.RunningClicker or EngineActivity.CountdownClicker;

    public bool IsRunning => _status.Activity == EngineActivity.RunningClicker;

    public bool IsCountingDown => _status.Activity == EngineActivity.CountdownClicker;

    public bool IsPaused => _status.Activity == EngineActivity.RunningClicker && _status.IsPaused;

    public string PrimaryButtonText => IsClickerActive
        ? (IsKeyTarget ? "Stop pressing" : "Stop clicking")
        : (IsKeyTarget ? "Start pressing" : "Start clicking");

    public SymbolRegular PrimaryButtonGlyph => IsClickerActive ? SymbolRegular.Stop20 : SymbolRegular.Play20;

    public bool StartButtonEnabled => IsClickerActive || CanStart;

    public string PauseButtonText => IsPaused ? "Resume" : "Pause";

    public bool PauseButtonEnabled => IsRunning;

    public string HotkeyChipText => HotkeyDisplay.Format(_profile.StartStopClickerHotkey);

    public bool HotkeyChipBound => _profile.StartStopClickerHotkey is not null;

    public string StripKind => _status.Activity switch
    {
        EngineActivity.RunningClicker when _status.IsPaused => "Paused",
        EngineActivity.RunningClicker => "Running",
        EngineActivity.CountdownClicker => "Countdown",
        EngineActivity.Error => "Error",
        _ => "Idle",
    };

    public string StripText => _status.Activity switch
    {
        EngineActivity.RunningClicker when _status.IsPaused => "Paused",
        EngineActivity.RunningClicker => IsKeyTarget ? "Pressing" : "Clicking",
        EngineActivity.CountdownClicker => "Starting soon",
        EngineActivity.Error => "Error",
        _ when _status.IsActive => "Clicker idle",
        _ => "Idle",
    };

    public string ClickCountText => _hideStaleIdleCounts
        ? "0"
        : _status.ClickCount.ToString("N0", CultureInfo.CurrentCulture);

    public string ElapsedText
    {
        get
        {
            if (_hideStaleIdleCounts)
            {
                return "00:00.0";
            }

            var elapsed = Math.Max(0, _status.ElapsedMs);
            var span = TimeSpan.FromMilliseconds(elapsed);
            return span.TotalHours >= 1
                ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
                : $"{span.Minutes:00}:{span.Seconds:00}.{span.Milliseconds / 100}";
        }
    }

    public bool HasProgress =>
        IsClickerActive && (_status.TargetClicks is > 0 || _status.TargetDurationMs is > 0);

    public double ProgressValue
    {
        get
        {
            if (_status.TargetClicks is > 0)
            {
                return Math.Clamp(100.0 * _status.ClickCount / _status.TargetClicks.Value, 0, 100);
            }

            if (_status.TargetDurationMs is > 0)
            {
                return Math.Clamp(100.0 * _status.ElapsedMs / _status.TargetDurationMs.Value, 0, 100);
            }

            return 0;
        }
    }

    public string ProgressText
    {
        get
        {
            if (_status.TargetClicks is > 0)
            {
                return $"{_status.ClickCount:N0} of {_status.TargetClicks.Value:N0} clicks";
            }

            if (_status.TargetDurationMs is > 0)
            {
                return $"{_status.ElapsedMs / 1000.0:0.0} / {_status.TargetDurationMs.Value / 1000.0:0.0} s";
            }

            return string.Empty;
        }
    }

    // Monitor ring
    public double RingPercent => HasProgress ? ProgressValue : 0.0;

    public bool RingHasTarget => HasProgress;

    public string RingCenterText => HasProgress ? $"{ProgressValue:0}%" : "∞";

    // CPS telemetry
    public ObservableCollection<double> CpsSamples { get; } = new();

    public string NowCpsText => _nowCps is { } now ? now.ToString("0.0", CultureInfo.InvariantCulture) : "—";

    public string AvgCpsText => _avgCps is { } avg && (avg > 0 || _nowCps is not null) ? avg.ToString("0.0", CultureInfo.InvariantCulture) : "—";

    public string PeakCpsText
    {
        get
        {
            // Peak can never be lower than the run average; keep the readouts internally consistent.
            var peak = Math.Max(_peakCps, _avgCps ?? 0);
            if (peak > 0)
            {
                return peak.ToString("0.0", CultureInfo.InvariantCulture);
            }

            return _nowCps is { } now && now > 0 ? now.ToString("0.0", CultureInfo.InvariantCulture) : "—";
        }
    }

    public string? EngineErrorText => _status.IsError
        ? (_status.Message ?? "Automation stopped. Press Stop All to clear.")
        : null;

    public string? InfoNoticeText => !_status.IsError && !string.IsNullOrWhiteSpace(_status.Message)
        ? _status.Message
        : null;

    /// <summary>Returns average and peak CPS for the clicker run that just ended (called before OnStatusChanged).</summary>
    public (double AverageCps, double PeakCps) CaptureRunStats(long clicks, double elapsedMs)
    {
        var avg = elapsedMs > 1.0 ? clicks / (elapsedMs / 1000.0) : 0.0;
        var peak = Math.Max(_peakCps, avg);
        if (peak <= 0)
        {
            peak = _nowCps ?? 0.0;
        }

        return (avg, peak);
    }

    private void ResetTelemetry()
    {
        _telemetryClicks = 0;
        _telemetryElapsedMs = 0;
        _lastSampleElapsedMs = 0;
        _lastSampleClicks = 0;
        _peakWindow.Clear();
        _peakCps = 0;
        _nowCps = null;
        _avgCps = null;
        CpsSamples.Clear();
        OnPropertyChanged(nameof(NowCpsText));
        OnPropertyChanged(nameof(AvgCpsText));
        OnPropertyChanged(nameof(PeakCpsText));
    }

    public void OnStatusChanged(EngineStatus status)
    {
        var wasActive = IsClickerActive;
        var wasRunning = _status.Activity == EngineActivity.RunningClicker;
        var wasCountdown = _status.Activity == EngineActivity.CountdownClicker;
        _status = status;

        if (status.Activity != EngineActivity.Idle)
        {
            _hideStaleIdleCounts = false;
        }

        if (IsClickerActive)
        {
            _engineValidationError = null;
        }

        // Telemetry: a new run starts when the clicker becomes active from a non-clicker state.
        var isRunning = status.Activity == EngineActivity.RunningClicker;
        var isCountdown = status.Activity == EngineActivity.CountdownClicker;
        if ((isCountdown || isRunning) && !wasActive)
        {
            ResetTelemetry();
        }

        if (isRunning)
        {
            if (!wasRunning)
            {
                // Countdown finished or direct start: baseline the first sample at this update.
                _telemetryClicks = status.ClickCount;
                _telemetryElapsedMs = status.ElapsedMs;
                _lastSampleElapsedMs = status.ElapsedMs;
                _lastSampleClicks = status.ClickCount;
                _avgCps = status.ElapsedMs > 0 ? status.ClickCount / (status.ElapsedMs / 1000.0) : null;
            }
            else
            {
                _telemetryClicks = status.ClickCount;
                _telemetryElapsedMs = status.ElapsedMs;
                var deltaMs = status.ElapsedMs - _lastSampleElapsedMs;
                if (deltaMs >= 60.0)
                {
                    var deltaClicks = Math.Max(0, status.ClickCount - _lastSampleClicks);
                    var sample = deltaClicks / (deltaMs / 1000.0);
                    _nowCps = sample;

                    // Peak is measured over a short rolling window (~500 ms of 10 Hz status samples)
                    // so UI update jitter cannot report a misleading instantaneous spike.
                    _peakWindow.Enqueue((status.ElapsedMs, status.ClickCount));
                    while (_peakWindow.Count > PeakWindowSamples + 1)
                    {
                        _peakWindow.Dequeue();
                    }

                    if (_peakWindow.Count >= 2)
                    {
                        var oldest = _peakWindow.Peek();
                        var windowMs = status.ElapsedMs - oldest.ElapsedMs;
                        if (windowMs >= 250.0)
                        {
                            var windowCps = Math.Max(0, status.ClickCount - oldest.Clicks) / (windowMs / 1000.0);
                            _peakCps = Math.Max(_peakCps, windowCps);
                        }
                    }

                    CpsSamples.Add(Math.Round(sample, 2));
                    while (CpsSamples.Count > 60)
                    {
                        CpsSamples.RemoveAt(0);
                    }

                    _lastSampleElapsedMs = status.ElapsedMs;
                    _lastSampleClicks = status.ClickCount;
                }

                if (status.ElapsedMs > 0)
                {
                    _avgCps = status.ClickCount / (status.ElapsedMs / 1000.0);
                }
            }
        }
        else if (wasRunning)
        {
            // Leaving RunningClicker: keep the last run's values visible.
                if (_telemetryElapsedMs > 0)
            {
                _avgCps = _telemetryClicks / (_telemetryElapsedMs / 1000.0);
            }
        }

        OnPropertyChanged(nameof(IsClickerActive));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsCountingDown));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(PauseButtonText));
        OnPropertyChanged(nameof(PauseButtonEnabled));
        RelayCommand.Requery();
        OnPropertyChanged(nameof(PrimaryButtonText));
        OnPropertyChanged(nameof(PrimaryButtonGlyph));
        OnPropertyChanged(nameof(StartButtonEnabled));
        OnPropertyChanged(nameof(StripKind));
        OnPropertyChanged(nameof(StripText));
        OnPropertyChanged(nameof(ClickCountText));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(HasProgress));
        OnPropertyChanged(nameof(ProgressValue));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(RingPercent));
        OnPropertyChanged(nameof(RingHasTarget));
        OnPropertyChanged(nameof(RingCenterText));
        OnPropertyChanged(nameof(NowCpsText));
        OnPropertyChanged(nameof(AvgCpsText));
        OnPropertyChanged(nameof(PeakCpsText));
        OnPropertyChanged(nameof(EngineErrorText));
        OnPropertyChanged(nameof(InfoNoticeText));
        if (wasActive != IsClickerActive)
        {
            NotifyValidation();
        }
    }

    public void RefreshHotkeys()
    {
        OnPropertyChanged(nameof(CaptureHotkeyText));
        OnPropertyChanged(nameof(CaptureHotkeyBound));
        OnPropertyChanged(nameof(HotkeyChipText));
        OnPropertyChanged(nameof(HotkeyChipBound));
        OnPropertyChanged(nameof(HoldHintText));
        OnPropertyChanged(nameof(ShowHoldHint));
    }

    // ------------------------------------------------------------------
    // Parsing helpers
    // ------------------------------------------------------------------

    private static string FormatNumber(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.0001
            ? Math.Round(value).ToString("0", CultureInfo.CurrentCulture)
            : value.ToString("0.##", CultureInfo.CurrentCulture);

    private static bool TryParseInt(string? text, out int value)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            value = 0;
            return true;
        }

        return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.CurrentCulture, out value)
            || int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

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
