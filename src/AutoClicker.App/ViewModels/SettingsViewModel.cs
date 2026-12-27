using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using AutoClicker.App.Services;
using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.App.ViewModels;

/// <summary>Appearance (theme dropdown + palette preview), global hotkeys, application options, and data folder.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly AppProfile _profile;
    private string? _resetError;

    public SettingsViewModel(MainViewModel main, AppProfile profile)
    {
        _main = main;
        _profile = profile;

        StartStopSlot = _main.CreateGlobalSlot(
            "Primary action hotkey",
            "Auto Clicker: clicks. Macro: plays. Settings: off.",
            GlobalHotkeyKind.StartStopClicker);

        CaptureSlot = _main.CreateGlobalSlot(
            "Capture Point",
            "Sets fixed click point (Auto Clicker).",
            GlobalHotkeyKind.CapturePoint);

        RecordSlot = _main.CreateGlobalSlot(
            "Record Macro",
            "Start/stop recording from any tab.",
            GlobalHotkeyKind.Record);

        StopMacroSlot = _main.CreateGlobalSlot(
            "Stop Macro",
            "Stops playback and holds.",
            GlobalHotkeyKind.StopMacro);

        PauseResumeSlot = _main.CreateGlobalSlot(
            "Pause / Resume",
            "Pauses or resumes active automation.",
            GlobalHotkeyKind.PauseResume);

        EmergencySlot = _main.CreateGlobalSlot(
            "Emergency Stop",
            "Halts everything and releases inputs. Required.",
            GlobalHotkeyKind.EmergencyStop,
            allowClear: false);

        ProfileSwitchSlot = _main.CreateGlobalSlot(
            "Next profile",
            "Stops automation and cycles profiles.",
            GlobalHotkeyKind.ProfileSwitch);

        ResetHotkeysCommand = new RelayCommand(ResetHotkeys);
        CopyPathCommand = new RelayCommand(CopyPath, () => CanUseDataFolder);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => CanUseDataFolder);

        ThemeOptions = ThemeCatalog.Order
            .Select(preference => new ThemeOptionViewModel(preference, ThemeCatalog.GetName(preference), ThemeCatalog.GetBadge(preference), ThemeCatalog.ResolvePalette(preference)))
            .ToList();

        AccentOptions = BuildAccentOptions();
        PreRollOptions = BuildPreRollOptions();

        EnsurePersistedAccentApplied();
        SyncThemeFromSettings();
    }

    public HotkeySlotViewModel StartStopSlot { get; }

    public HotkeySlotViewModel CaptureSlot { get; }

    public HotkeySlotViewModel RecordSlot { get; }

    public HotkeySlotViewModel StopMacroSlot { get; }

    public HotkeySlotViewModel PauseResumeSlot { get; }

    public HotkeySlotViewModel EmergencySlot { get; }

    public HotkeySlotViewModel ProfileSwitchSlot { get; }

    public RelayCommand ResetHotkeysCommand { get; }

    public RelayCommand CopyPathCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public IReadOnlyList<ThemeOptionViewModel> ThemeOptions { get; }

    /// <summary>"Theme default" plus the curated accent colour presets shown as chips in Appearance.</summary>
    public IReadOnlyList<AccentOptionViewModel> AccentOptions { get; }

    /// <summary>Recording pre-roll choices: Off (0 s), 1 s, 2 s, 3 s, 5 s.</summary>
    public IReadOnlyList<PreRollOptionViewModel> PreRollOptions { get; }

    /// <summary>Swatches for the "Palette preview" inset (Canvas / Surface / Text / Accent / Secondary).</summary>
    public ObservableCollection<PaletteSwatchViewModel> PaletteSwatches { get; } = new();

    public string? ResetError
    {
        get => _resetError;
        private set
        {
            if (Set(ref _resetError, value))
            {
                OnPropertyChanged(nameof(HasResetError));
            }
        }
    }

    public bool HasResetError => !string.IsNullOrEmpty(_resetError);

    public string ResetNote => "Resets global hotkeys to defaults. Macro triggers aren't changed.";

    public void RefreshSlots()
    {
        StartStopSlot.Refresh();
        CaptureSlot.Refresh();
        RecordSlot.Refresh();
        StopMacroSlot.Refresh();
        PauseResumeSlot.Refresh();
        EmergencySlot.Refresh();
        ProfileSwitchSlot.Refresh();
        OnPropertyChanged(nameof(ResetNote));
    }

    private void ResetHotkeys()
    {
        var clone = _profile.Clone();
        ApplyDefaults(clone);

        ValidationResult result;
        try
        {
            result = ProfileValidator.ValidateHotkeys(clone, null);
        }
        catch (Exception ex)
        {
            ResetError = "Couldn't validate the default hotkeys: " + ex.Message;
            return;
        }

        if (!result.IsValid)
        {
            ResetError = "Can't reset: " + MacroViewModel.FormatHotkeyValidationError(result.ErrorSummary)
                + " A macro trigger may be using a default key.";
            return;
        }

        ResetError = null;
        ApplyDefaults(_profile);
        _main.Settings.ProfileSwitchHotkey = null;
        _main.SaveSettingsNow();
        StartStopSlot.ClearError();
        CaptureSlot.ClearError();
        RecordSlot.ClearError();
        StopMacroSlot.ClearError();
        PauseResumeSlot.ClearError();
        EmergencySlot.ClearError();
        ProfileSwitchSlot.ClearError();
        _main.NotifyGlobalHotkeysChanged();
        _main.ShowToast("Global hotkeys reset to defaults.", ToastKind.Success);
    }

    private static void ApplyDefaults(AppProfile profile)
    {
        profile.StartStopClickerHotkey = HotkeyDefaults.F6;
        profile.CapturePointHotkey = HotkeyDefaults.F5;
        profile.RecordHotkey = HotkeyDefaults.F7;
        profile.StopMacroHotkey = HotkeyDefaults.F8;
        profile.PauseResumeHotkey = HotkeyDefaults.F9;
        profile.EmergencyStopHotkey = HotkeyDefaults.Pause;
    }

    // ------------------------------------------------------------------
    // Appearance (theme dropdown + palette preview)
    // ------------------------------------------------------------------

    /// <summary>Two-way SelectedItem for the theme dropdown; selecting an item applies and saves the theme.</summary>
    public ThemeOptionViewModel? SelectedThemeOption
    {
        get => ThemeOptions.FirstOrDefault(o => o.Preference == _main.Settings.Theme);
        set
        {
            if (value is null)
            {
                return;
            }

            _main.SetTheme(value.Preference);
        }
    }

    // ------------------------------------------------------------------
    // Custom accent colour picker
    // ------------------------------------------------------------------

    /// <summary>Normalized custom accent (#RRGGBB) or null when the theme/system accent is in use.</summary>
    public string? SelectedAccentHex => ThemeService.NormalizeAccentOverride(_main.Settings.AccentColorOverride);

    public bool IsAccentCustom => SelectedAccentHex is not null;

    /// <summary>Short badge label such as "CUSTOM #22D3EE"; empty when the theme default is active.</summary>
    public string AccentCustomLabel => SelectedAccentHex is { } hex ? $"CUSTOM {hex}" : string.Empty;

    /// <summary>Called by MainViewModel after SetTheme so the dropdown selection and palette preview stay in sync.</summary>
    public void SyncThemeFromSettings()
    {
        var current = _main.Settings.Theme;
        foreach (var option in ThemeOptions)
        {
            option.SetSelected(option.Preference == current);
        }

        SyncAccentFromSettings();
        SyncPreRollFromSettings();
        OnPropertyChanged(nameof(SelectedThemeOption));
    }

    /// <summary>Re-selects the accent chip matching the persisted override and refreshes the palette preview.</summary>
    public void SyncAccentFromSettings()
    {
        var selected = SelectedAccentHex;
        foreach (var option in AccentOptions)
        {
            option.SetSelected(option.IsDefault
                ? selected is null
                : string.Equals(option.Hex, selected, StringComparison.OrdinalIgnoreCase));
        }

        OnPropertyChanged(nameof(SelectedAccentHex));
        OnPropertyChanged(nameof(IsAccentCustom));
        OnPropertyChanged(nameof(AccentCustomLabel));
        UpdatePalettePreview();
    }

    private IReadOnlyList<AccentOptionViewModel> BuildAccentOptions()
    {
        var options = new List<AccentOptionViewModel>
        {
            new(
                hex: null,
                name: "Theme default",
                automationName: "Theme default accent",
                tooltip: "Theme default accent",
                swatchBrush: Brushes.Transparent,
                useLightCheck: false,
                onSelected: OnAccentOptionSelected),
        };

        foreach (var preset in ThemeCatalog.AccentPresets)
        {
            options.Add(new AccentOptionViewModel(
                preset.Hex,
                preset.Name,
                $"{preset.Name} accent",
                $"{preset.Name} accent ({preset.Hex})",
                ThemeCatalog.CreateBrush(preset.Hex),
                useLightCheck: ThemeCatalog.GetReadableInkHex(preset.Hex) == "#FFFFFF",
                onSelected: OnAccentOptionSelected));
        }

        return options;
    }

    private void OnAccentOptionSelected(AccentOptionViewModel option) => SelectAccent(option);

    private void SelectAccent(AccentOptionViewModel? option)
    {
        if (option is null)
        {
            return;
        }

        var normalized = option.IsDefault ? null : ThemeService.NormalizeAccentOverride(option.Hex);
        if (string.Equals(SelectedAccentHex, normalized, StringComparison.OrdinalIgnoreCase))
        {
            SyncAccentFromSettings();
            return;
        }

        _main.Settings.AccentColorOverride = normalized;

        // Apply live. MainViewModel.ApplyThemeFromSettings forwards the override to ThemeService and reapplies the
        // active theme; the fallback keeps the service in lockstep if it has not been forwarded yet.
        try
        {
            _main.ApplyThemeFromSettings();
        }
        catch
        {
            // Theme application is best-effort; the choice is still persisted below.
        }

        if (!string.Equals(ThemeService.CurrentAccentOverride, normalized, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                ThemeService.SetAccentOverride(normalized);
            }
            catch
            {
                // Ignore: the preference is saved and applied on next launch.
            }
        }

        _main.SaveSettingsNow();
        SyncAccentFromSettings();
    }

    /// <summary>Makes sure ThemeService reflects the persisted override once Settings is constructed.</summary>
    private void EnsurePersistedAccentApplied()
    {
        var persisted = ThemeService.NormalizeAccentOverride(_main.Settings.AccentColorOverride);
        if (string.Equals(persisted, ThemeService.CurrentAccentOverride, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            ThemeService.SetAccentOverride(persisted);
        }
        catch
        {
            // Theme application is best-effort.
        }
    }

    private void UpdatePalettePreview()
    {
        var palette = ThemeCatalog.ResolvePalette(_main.Settings.Theme, SelectedAccentHex);
        PaletteSwatches.Clear();
        PaletteSwatches.Add(new PaletteSwatchViewModel("Canvas", palette.Canvas));
        PaletteSwatches.Add(new PaletteSwatchViewModel("Surface", palette.Surface));
        PaletteSwatches.Add(new PaletteSwatchViewModel("Text", palette.Text));
        PaletteSwatches.Add(new PaletteSwatchViewModel("Accent", palette.Accent));
        PaletteSwatches.Add(new PaletteSwatchViewModel("Secondary", palette.Secondary));
    }

    // ------------------------------------------------------------------
    // Application options
    // ------------------------------------------------------------------

    public bool UseTrayIcon
    {
        get => _main.Settings.UseTrayIcon;
        set
        {
            if (_main.Settings.UseTrayIcon == value)
            {
                return;
            }

            _main.Settings.UseTrayIcon = value;
            _main.SaveSettingsNow();
            _main.OnTraySettingsChanged();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanMinimizeToTray));
            OnPropertyChanged(nameof(MinimizeToTrayNote));
        }
    }

    public bool MinimizeToTrayOnClose
    {
        get => _main.Settings.MinimizeToTrayOnClose;
        set
        {
            if (_main.Settings.MinimizeToTrayOnClose == value)
            {
                return;
            }

            _main.Settings.MinimizeToTrayOnClose = value;
            _main.SaveSettingsNow();
            OnPropertyChanged();
        }
    }

    public bool CanMinimizeToTray => _main.Settings.UseTrayIcon;

    public string MinimizeToTrayNote => _main.Settings.UseTrayIcon
        ? "Close button hides to tray; exit from the tray menu."
        : "Requires tray icon.";

    /// <summary>Shows/hides the always-on-top mini HUD and persists the preference.</summary>
    public bool ShowMiniHud
    {
        get => _main.Settings.ShowMiniHud;
        set
        {
            if (_main.Settings.ShowMiniHud == value)
            {
                return;
            }

            _main.SetShowMiniHud(value);
        }
    }

    public void SyncShowMiniHud() => OnPropertyChanged(nameof(ShowMiniHud));

    public bool ShowHudCounter
    {
        get => _main.Settings.ShowHudCounter;
        set
        {
            if (_main.Settings.ShowHudCounter == value) return;
            _main.Settings.ShowHudCounter = value;
            _main.SaveSettingsNow();
            _main.NotifyHudOptionsChanged();
            OnPropertyChanged();
        }
    }

    public bool ShowHudTimer
    {
        get => _main.Settings.ShowHudTimer;
        set
        {
            if (_main.Settings.ShowHudTimer == value) return;
            _main.Settings.ShowHudTimer = value;
            _main.SaveSettingsNow();
            _main.NotifyHudOptionsChanged();
            OnPropertyChanged();
        }
    }

    public bool ShowHudGraph
    {
        get => _main.Settings.ShowHudGraph;
        set
        {
            if (_main.Settings.ShowHudGraph == value) return;
            _main.Settings.ShowHudGraph = value;
            _main.SaveSettingsNow();
            _main.NotifyHudOptionsChanged();
            OnPropertyChanged();
        }
    }

    public bool ShowHudBadge
    {
        get => _main.Settings.ShowHudBadge;
        set
        {
            if (_main.Settings.ShowHudBadge == value) return;
            _main.Settings.ShowHudBadge = value;
            _main.SaveSettingsNow();
            _main.NotifyHudOptionsChanged();
            OnPropertyChanged();
        }
    }

    // ------------------------------------------------------------------
    // Recording pre-roll
    // ------------------------------------------------------------------

    private static readonly int[] PreRollValues = { 0, 1, 2, 3, 5 };

    /// <summary>
    /// Optional countdown before recording captures input, clamped to RecordingLimits (0–5 s). 0 (Off) keeps
    /// recording instant after F7/Record. Changing it reconfigures the engine and persists immediately.
    /// </summary>
    public int RecordingPreRollSeconds
    {
        get => Math.Clamp(_main.Settings.RecordingPreRollSeconds, RecordingLimits.MinPreRollSeconds, RecordingLimits.MaxPreRollSeconds);
        set
        {
            var clamped = Math.Clamp(value, RecordingLimits.MinPreRollSeconds, RecordingLimits.MaxPreRollSeconds);
            if (_main.Settings.RecordingPreRollSeconds == clamped)
            {
                SyncPreRollFromSettings();
                return;
            }

            _main.Settings.RecordingPreRollSeconds = clamped;
            _main.ConfigureEngine();
            _main.SaveSettingsNow();
            SyncPreRollFromSettings();
        }
    }

    /// <summary>Re-selects the pre-roll segment matching the persisted value (nearest option for non-preset values).</summary>
    public void SyncPreRollFromSettings()
    {
        var seconds = RecordingPreRollSeconds;
        var selected = PreRollOptions.FirstOrDefault(o => o.Seconds == seconds)
            ?? PreRollOptions.OrderBy(o => Math.Abs(o.Seconds - seconds)).First();
        foreach (var option in PreRollOptions)
        {
            option.SetSelected(ReferenceEquals(option, selected));
        }

        OnPropertyChanged(nameof(RecordingPreRollSeconds));
    }

    private IReadOnlyList<PreRollOptionViewModel> BuildPreRollOptions()
    {
        var options = new List<PreRollOptionViewModel>();
        foreach (var seconds in PreRollValues)
        {
            var label = seconds == 0 ? "Off" : $"{seconds} s";
            var automationName = seconds == 0
                ? "Recording pre-roll off"
                : $"{seconds} {(seconds == 1 ? "second" : "seconds")} recording pre-roll";
            var tooltip = seconds == 0
                ? "Start recording immediately."
                : $"Wait {seconds} {(seconds == 1 ? "second" : "seconds")} before capture.";
            options.Add(new PreRollOptionViewModel(seconds, label, automationName, tooltip, OnPreRollOptionSelected));
        }

        return options;
    }

    private void OnPreRollOptionSelected(PreRollOptionViewModel option) => RecordingPreRollSeconds = option.Seconds;

    // ------------------------------------------------------------------
    // Data
    // ------------------------------------------------------------------

    public string DataDirectory => _main.Store?.DataDirectory ?? "Unavailable";

    public bool PersistenceEnabled => _main.PersistenceEnabled;

    public bool CanUseDataFolder => _main.PersistenceEnabled && _main.Store is not null;

    public string? DataNote => _main.PersistenceEnabled
        ? null
        : "Saving is off: saved data couldn't be loaded. Existing files are untouched.";

    private void CopyPath()
    {
        try
        {
            Clipboard.SetText(DataDirectory);
            _main.ShowToast("Path copied.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _main.ShowToast("Couldn't copy the path: " + ex.Message, ToastKind.Error);
        }
    }

    private void OpenFolder() => _main.OpenDataFolder();
}

/// <summary>One item in the Settings theme dropdown: 4-swatch palette strip, name, badge and selected check.</summary>
public sealed class ThemeOptionViewModel : ObservableObject
{
    private bool _isSelected;

    public ThemeOptionViewModel(ThemePreference preference, string name, string badge, ThemePaletteInfo palette)
    {
        Preference = preference;
        Name = name;
        Badge = badge;
        Palette = palette;
        // UIA ListItem name: theme name plus badge, e.g. "Nord, Coding Dark" / "System, Follows Windows".
        AutomationName = $"{name}, {badge.Replace(" · ", " ")}";
        Swatch1 = ThemeCatalog.CreateBrush(palette.Canvas);
        Swatch2 = ThemeCatalog.CreateBrush(palette.Surface);
        Swatch3 = ThemeCatalog.CreateBrush(palette.Accent);
        Swatch4 = ThemeCatalog.CreateBrush(palette.Secondary);
    }

    public ThemePreference Preference { get; }

    public string Name { get; }

    public string Badge { get; }

    public string AutomationName { get; }

    public ThemePaletteInfo Palette { get; }

    public Brush Swatch1 { get; }

    public Brush Swatch2 { get; }

    public Brush Swatch3 { get; }

    public Brush Swatch4 { get; }

    public bool IsSelected
    {
        get => _isSelected;
        private set => Set(ref _isSelected, value);
    }

    public void SetSelected(bool selected) => IsSelected = selected;
}

/// <summary>One selectable swatch in the Settings → Appearance accent colour picker (preset or "Theme default").</summary>
public sealed class AccentOptionViewModel : ObservableObject
{
    private readonly Action<AccentOptionViewModel> _onSelected;
    private bool _isSelected;

    public AccentOptionViewModel(
        string? hex,
        string name,
        string automationName,
        string tooltip,
        Brush swatchBrush,
        bool useLightCheck,
        Action<AccentOptionViewModel> onSelected)
    {
        Hex = hex;
        Name = name;
        AutomationName = automationName;
        Tooltip = tooltip;
        SwatchBrush = swatchBrush;
        UseLightCheck = useLightCheck;
        _onSelected = onSelected;
    }

    /// <summary>Normalized #RRGGBB override, or null for the "Theme default" chip.</summary>
    public string? Hex { get; }

    public bool IsDefault => Hex is null;

    public string Name { get; }

    public string AutomationName { get; }

    public string Tooltip { get; }

    public Brush SwatchBrush { get; }

    /// <summary>True when the selected-check glyph should be white (contrast-picked against the swatch).</summary>
    public bool UseLightCheck { get; }

    /// <summary>Two-way IsChecked target for the chip RadioButton; checking a chip notifies the owner.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value) && value)
            {
                _onSelected(this);
            }
        }
    }

    /// <summary>Programmatic selection sync that does not notify the owner.</summary>
    public void SetSelected(bool selected) => Set(ref _isSelected, selected);
}

/// <summary>One option in the Recording pre-roll segmented control (Off, 1 s, 2 s, 3 s, 5 s).</summary>
public sealed class PreRollOptionViewModel : ObservableObject
{
    private readonly Action<PreRollOptionViewModel> _onSelected;
    private bool _isSelected;

    public PreRollOptionViewModel(int seconds, string label, string automationName, string tooltip, Action<PreRollOptionViewModel> onSelected)
    {
        Seconds = seconds;
        Label = label;
        AutomationName = automationName;
        Tooltip = tooltip;
        _onSelected = onSelected;
    }

    public int Seconds { get; }

    public string Label { get; }

    public string AutomationName { get; }

    public string Tooltip { get; }

    /// <summary>Two-way IsChecked target for the segment RadioButton; checking a segment notifies the owner.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value) && value)
            {
                _onSelected(this);
            }
        }
    }

    /// <summary>Programmatic selection sync that does not notify the owner.</summary>
    public void SetSelected(bool selected) => Set(ref _isSelected, selected);
}

/// <summary>One labelled colour swatch in the Palette preview inset.</summary>
public sealed class PaletteSwatchViewModel
{
    public PaletteSwatchViewModel(string label, string hex)
    {
        Label = label.ToUpperInvariant();
        Hex = hex.ToUpperInvariant();
        Brush = ThemeCatalog.CreateBrush(hex);
    }

    public string Label { get; }

    public string Hex { get; }

    public Brush Brush { get; }
}
