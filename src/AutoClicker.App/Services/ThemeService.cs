using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using AutoClicker.Core.Models;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AutoClicker.App.Services;

/// <summary>
/// Applies System / Light / Dark and the coding themes live. WPF-UI handles the base Fluent theme,
/// the Mica backdrop (with automatic fallback) and the system accent; the app then swaps its own
/// token dictionary. Coding themes also carry their own accent palette, which is promoted to direct
/// application resources so it wins over the system accent WPF-UI applied a moment earlier.
/// An optional custom accent override (#RRGGBB) is promoted the same way after the theme is applied,
/// so it wins over both the system accent and coding-theme accents until it is cleared.
/// </summary>
public static class ThemeService
{
    private static readonly string[] ThemeFiles =
    {
        "Light.xaml", "Dark.xaml", "HighContrast.xaml",
        "nord.xaml", "dracula.xaml", "monokai.xaml", "tokyonight.xaml", "catppuccinmocha.xaml", "gruvbox.xaml", "solarizedlight.xaml",
    };

    // Text placed on top of an accent fill: plain white or the Workbench carbon ink, whichever contrasts more.
    private static readonly Color OnAccentWhite = Colors.White;
    private static readonly Color OnAccentDarkInk = Color.FromRgb(0x0B, 0x0F, 0x14);

    private static readonly List<string> PromotedKeys = new();
    private static readonly List<string> OverrideKeys = new();

    private static bool _initialized;
    private static ThemePreference _preference = ThemePreference.System;
    private static ResourceDictionary? _themeDictionary;
    private static string? _accentOverride;

    public static ThemePreference Current => _preference;

    /// <summary>Normalized custom accent (#RRGGBB) or null when the active theme/windows accent is used.</summary>
    public static string? CurrentAccentOverride => _accentOverride;

    public static void Initialize(ThemePreference initial, string? accentOverride = null)
    {
        _accentOverride = NormalizeAccentOverride(accentOverride);
        if (!_initialized)
        {
            _initialized = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        Apply(initial);
    }

    public static void Apply(ThemePreference preference)
    {
        _preference = preference;
        ApplyCore();
    }

    /// <summary>Sets or clears the user accent override and reapplies the active theme immediately.</summary>
    public static void SetAccentOverride(string? accentOverrideHex)
    {
        _accentOverride = NormalizeAccentOverride(accentOverrideHex);
        if (_initialized)
        {
            ApplyCore();
        }
    }

    internal static string? NormalizeAccentOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (!trimmed.StartsWith('#'))
        {
            trimmed = "#" + trimmed;
        }

        if (trimmed.Length != 7)
        {
            return null;
        }

        for (var i = 1; i < trimmed.Length; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i]))
            {
                return null;
            }
        }

        return trimmed.ToUpperInvariant();
    }

    private static void ApplyCore()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var isSystem = _preference == ThemePreference.System;

        // High contrast only applies when following Windows; explicit themes always use their own palette.
        var useHighContrast = false;
        if (isSystem)
        {
            try
            {
                useHighContrast = ApplicationThemeManager.IsSystemHighContrast();
            }
            catch
            {
                // Ignore: fall back to normal themes.
            }
        }

        var systemDark = false;
        if (isSystem)
        {
            try
            {
                systemDark = ApplicationThemeManager.GetSystemTheme() is SystemTheme.Dark or SystemTheme.HCBlack;
            }
            catch
            {
                // Ignore: default to light.
            }
        }

        ApplicationTheme baseTheme;
        string dictionaryName;

        if (useHighContrast)
        {
            baseTheme = ApplicationTheme.HighContrast;
            dictionaryName = "HighContrast.xaml";
        }
        else
        {
            switch (_preference)
            {
                case ThemePreference.Light:
                    baseTheme = ApplicationTheme.Light;
                    dictionaryName = "Light.xaml";
                    break;
                case ThemePreference.Dark:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "Dark.xaml";
                    break;
                case ThemePreference.Nord:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "nord.xaml";
                    break;
                case ThemePreference.Dracula:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "dracula.xaml";
                    break;
                case ThemePreference.Monokai:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "monokai.xaml";
                    break;
                case ThemePreference.TokyoNight:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "tokyonight.xaml";
                    break;
                case ThemePreference.CatppuccinMocha:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "catppuccinmocha.xaml";
                    break;
                case ThemePreference.Gruvbox:
                    baseTheme = ApplicationTheme.Dark;
                    dictionaryName = "gruvbox.xaml";
                    break;
                case ThemePreference.SolarizedLight:
                    baseTheme = ApplicationTheme.Light;
                    dictionaryName = "solarizedlight.xaml";
                    break;
                default:
                    baseTheme = systemDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
                    dictionaryName = systemDark ? "Dark.xaml" : "Light.xaml";
                    break;
            }
        }

        // 1. Drop any accent overrides promoted by a previous coding theme. WPF-UI writes its accent keys
        //    straight into Application.Resources, so clearing ours first lets System/Light/Dark return to
        //    the freshly applied system accent.
        RemovePromotedOverrides(app);

        // 2. Apply the WPF-UI base theme, Mica backdrop and system accent first.
        try
        {
            ApplicationThemeManager.Apply(baseTheme, WindowBackdropType.Mica, true);
        }
        catch
        {
            // Backdrop/accent application is best-effort (for example on Windows 10).
        }

        // 2b. With an explicit accent override, let WPF-UI derive its own accent token set from the override
        //     (extra built-in control keys we do not pin below). Skipped for high contrast, where step 5
        //     promotes the exact override values itself.
        Color? overrideColor = _accentOverride is null ? null : ParseHexColor(_accentOverride);
        if (overrideColor is Color accentColor && !useHighContrast)
        {
            try
            {
                ApplicationAccentColorManager.Apply(accentColor, baseTheme, false, false);
            }
            catch
            {
                // Best-effort; the explicit override keys promoted in step 5 are authoritative.
            }
        }

        // 3. Swap our token dictionary and merge it last so it overrides WPF-UI's theme dictionary.
        ResourceDictionary? next = null;
        try
        {
            next = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Keyline;component/Themes/{dictionaryName}", UriKind.Absolute),
            };

            var merged = app.Resources.MergedDictionaries;
            var previous = _themeDictionary ?? FindExistingThemeDictionary(merged);
            if (previous is not null)
            {
                merged.Remove(previous);
            }

            merged.Add(next);
            _themeDictionary = next;
        }
        catch
        {
            // Keep the previous tokens if the dictionary can't be loaded.
        }

        // 4. Coding themes define their own accent palette (and matching WPF-UI control colours). Promote those
        //    entries to direct application resources so they take precedence over the system accent from step 2.
        //    Light/Dark/System/HighContrast dictionaries only define App.* tokens and are left untouched.
        if (next is not null)
        {
            foreach (var key in next.Keys)
            {
                if (key is string name && !name.StartsWith("App.", StringComparison.Ordinal))
                {
                    try
                    {
                        app.Resources[name] = next[key];
                        PromotedKeys.Add(name);
                    }
                    catch
                    {
                        // Ignore individual key failures; the merged dictionary still provides the value.
                    }
                }
            }
        }

        // 5. An explicit custom accent override wins over everything above: system accent, coding-theme
        //    accents and the WPF-UI control keys derived from them. Values are derived from the override
        //    against the active theme's surface so accent text/icons stay readable and text on accent
        //    fills always meets AA contrast.
        if (overrideColor is Color customAccent)
        {
            ApplyAccentOverride(app, customAccent, next, useHighContrast);
        }
    }

    // ------------------------------------------------------------------
    // Custom accent override
    // ------------------------------------------------------------------

    private static void ApplyAccentOverride(Application app, Color accent, ResourceDictionary? themeDictionary, bool highContrast)
    {
        var darkBase = TryGetColor(themeDictionary, "App.Canvas") is Color canvas && IsDarkSurfaceColor(canvas);
        var surface = TryGetColor(themeDictionary, "App.Surface")
            ?? (darkBase ? Color.FromRgb(0x13, 0x19, 0x22) : Color.FromRgb(0xFF, 0xFF, 0xFF));
        var darkSurface = IsDarkSurfaceColor(surface);

        // Text on accent fills: pick whichever of white / carbon ink contrasts more with the override.
        var onAccent = ChooseOnAccentInk(accent);
        var onAccentDisabled = Mix(onAccent, accent, 0.5);

        // Filled accent states (primary buttons, Start button, tabs, progress, toggles).
        var fillHover = darkSurface ? Mix(accent, OnAccentWhite, 0.12) : Mix(accent, OnAccentDarkInk, 0.10);
        var fillPressed = darkSurface ? Mix(accent, OnAccentDarkInk, 0.14) : Mix(accent, OnAccentDarkInk, 0.22);
        var fillDisabled = Mix(accent, surface, darkSurface ? 0.72 : 0.66);

        // Accent text / icons on surfaces: keep the raw override when it already reaches AA (4.5:1);
        // otherwise move it toward white (dark surfaces) or carbon ink (light surfaces) until it does.
        var badgeBackground = Mix(surface, accent, darkSurface ? 0.20 : 0.14);
        var accentTextPrimary = EnsureContrast(accent, surface, 4.5);
        accentTextPrimary = EnsureContrast(accentTextPrimary, badgeBackground, 4.5);
        var inkToward = darkSurface ? OnAccentWhite : OnAccentDarkInk;
        var accentTextSecondary = EnsureContrast(Mix(accentTextPrimary, inkToward, 0.15), badgeBackground, 4.5);
        var accentTextTertiary = EnsureContrast(Mix(accentTextPrimary, surface, 0.22), badgeBackground, 4.5);
        var accentTextDisabled = Mix(accentTextPrimary, surface, 0.62);

        // Selected surfaces/borders pick up the override so selection reads as the same accent.
        var selectedSurface = Mix(surface, accent, darkSurface ? 0.18 : 0.14);
        // Translucent chip behind keycap text on accent-filled buttons: darken behind white text, lighten behind dark ink.
        var onAccentChipBackground = onAccent == OnAccentWhite
            ? WithAlpha(OnAccentDarkInk, 0x33)
            : WithAlpha(OnAccentWhite, 0x40);

        void PutBrush(string key, Color color) => SetAccentResource(app, key, CreateFrozenBrush(color));
        void PutColor(string key, Color color) => SetAccentResource(app, key, color);

        // --- Accent fill brushes (and the WPF-UI selected-text background) ---
        PutBrush("AccentFillColorDefaultBrush", accent);
        PutBrush("AccentFillColorSecondaryBrush", fillHover);
        PutBrush("AccentFillColorTertiaryBrush", fillPressed);
        PutBrush("AccentFillColorDisabledBrush", fillDisabled);
        PutBrush("AccentFillColorSelectedTextBackgroundBrush", accent);

        // --- Accent text/icon brushes on surfaces (AA-checked against the theme surface) ---
        PutBrush("AccentTextFillColorPrimaryBrush", accentTextPrimary);
        PutBrush("AccentTextFillColorSecondaryBrush", accentTextSecondary);
        PutBrush("AccentTextFillColorTertiaryBrush", accentTextTertiary);
        PutBrush("AccentTextFillColorDisabledBrush", accentTextDisabled);

        // --- Text on accent fills ---
        PutBrush("TextOnAccentFillColorPrimaryBrush", onAccent);
        PutBrush("TextOnAccentFillColorSecondaryBrush", onAccent);
        PutBrush("TextOnAccentFillColorDisabledBrush", onAccentDisabled);
        PutBrush("TextOnAccentFillColorSelectedTextBrush", onAccent);

        // --- WPF-UI accent buttons (used by built-in controls/menus) ---
        PutBrush("AccentButtonBackground", accent);
        PutBrush("AccentButtonBackgroundPointerOver", fillHover);
        PutBrush("AccentButtonBackgroundPressed", fillPressed);
        PutBrush("AccentButtonForeground", onAccent);
        PutBrush("AccentButtonForegroundPointerOver", onAccent);
        PutBrush("AccentButtonForegroundPressed", onAccent);
        PutBrush("AccentButtonBorderBrushPressed", fillPressed);

        // --- System accent brushes WPF-UI controls bind to ---
        PutBrush("SystemFillColorAttentionBrush", accent);
        PutBrush("SystemAccentColorBrush", accent);
        PutBrush("SystemAccentColorPrimaryBrush", accent);
        PutBrush("SystemAccentColorSecondaryBrush", fillHover);
        PutBrush("SystemAccentColorTertiaryBrush", fillPressed);

        // --- Strokes drawn on accent fills (translucent on-accent ink, matching the coding themes) ---
        PutBrush("ControlStrokeColorOnAccentDefaultBrush", WithAlpha(onAccent, 0x33));
        PutBrush("ControlStrokeColorOnAccentSecondaryBrush", WithAlpha(onAccent, 0x26));
        PutBrush("ControlStrokeColorOnAccentTertiaryBrush", WithAlpha(onAccent, 0x14));

        // --- Accent-derived WPF-UI control tokens (coding themes carry these too) ---
        PutBrush("ComboBoxBorderBrushFocused", accent);
        PutBrush("ComboBoxItemPillFillBrush", accent);
        PutBrush("ToggleSwitchFillOn", accent);
        PutBrush("ToggleSwitchFillOnPointerOver", fillHover);
        PutBrush("ToggleSwitchFillOnPressed", fillPressed);
        PutBrush("ToggleSwitchFillOnDisabled", fillDisabled);
        PutBrush("ToggleSwitchStrokeOn", accent);
        PutBrush("ToggleSwitchStrokeOnPointerOver", fillHover);
        PutBrush("ToggleSwitchStrokeOnPressed", fillPressed);
        PutBrush("ToggleSwitchStrokeOnDisabled", fillDisabled);
        PutBrush("ToggleSwitchKnobFillOn", onAccent);
        PutBrush("ToggleSwitchKnobFillOnPointerOver", onAccent);
        PutBrush("ToggleSwitchKnobFillOnPressed", onAccent);
        PutBrush("ToggleSwitchKnobFillOnDisabled", onAccentDisabled);
        PutBrush("ProgressBarForeground", accent);

        // --- Color resources (WPF-UI and app code read these directly in places) ---
        PutColor("AccentFillColorDefault", accent);
        PutColor("AccentFillColorSecondary", fillHover);
        PutColor("AccentFillColorTertiary", fillPressed);
        PutColor("AccentFillColorDisabled", fillDisabled);
        PutColor("AccentTextFillColorPrimary", accentTextPrimary);
        PutColor("AccentTextFillColorSecondary", accentTextSecondary);
        PutColor("AccentTextFillColorTertiary", accentTextTertiary);
        PutColor("AccentTextFillColorDisabled", accentTextDisabled);
        PutColor("TextOnAccentFillColorPrimary", onAccent);
        PutColor("TextOnAccentFillColorSecondary", onAccent);
        PutColor("TextOnAccentFillColorDisabled", onAccentDisabled);
        PutColor("TextOnAccentFillColorSelectedText", onAccent);
        PutColor("SystemAccentColor", accent);
        PutColor("SystemAccentColorPrimary", accent);
        PutColor("SystemAccentColorSecondary", fillHover);
        PutColor("SystemAccentColorTertiary", fillPressed);

        // --- App.* accent tokens used by Workbench controls ---
        PutBrush("App.TextOnAccent", onAccent);
        PutBrush("App.OnAccentChipBackground", onAccentChipBackground);
        PutBrush("App.OnAccentChipForeground", onAccent);

        // High contrast keeps Windows' highlight pair for badges and selection so those surfaces stay system-legible.
        if (!highContrast)
        {
            PutBrush("App.BadgeAccentBackground", badgeBackground);
            PutBrush("App.BadgeAccentForeground", accentTextPrimary);
            PutBrush("App.SurfaceSelected", selectedSurface);
            PutBrush("App.SurfaceSelectedBorder", accent);
        }
    }

    private static void SetAccentResource(Application app, string key, object value)
    {
        try
        {
            app.Resources[key] = value;
            if (!OverrideKeys.Contains(key))
            {
                OverrideKeys.Add(key);
            }
        }
        catch
        {
            // Ignore individual key failures.
        }
    }

    private static void RemovePromotedOverrides(Application app)
    {
        foreach (var key in PromotedKeys)
        {
            TryRemoveResource(app, key);
        }

        PromotedKeys.Clear();

        foreach (var key in OverrideKeys)
        {
            TryRemoveResource(app, key);
        }

        OverrideKeys.Clear();
    }

    private static void TryRemoveResource(Application app, string key)
    {
        try
        {
            app.Resources.Remove(key);
        }
        catch
        {
            // Ignore cleanup failures.
        }
    }

    private static Color? ParseHexColor(string? hex)
    {
        var normalized = NormalizeAccentOverride(hex);
        if (normalized is null)
        {
            return null;
        }

        return Color.FromRgb(
            Convert.ToByte(normalized.Substring(1, 2), 16),
            Convert.ToByte(normalized.Substring(3, 2), 16),
            Convert.ToByte(normalized.Substring(5, 2), 16));
    }

    private static Color? TryGetColor(ResourceDictionary? dictionary, string key)
    {
        try
        {
            if (dictionary is null || !dictionary.Contains(key))
            {
                return null;
            }

            return dictionary[key] switch
            {
                SolidColorBrush brush => brush.Color,
                Color color => color,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// White or carbon ink, whichever contrasts more with the accent fill. For the narrow mid-luminance band
    /// where neither reaches AA, pure black is used instead so text on accent fills always meets 4.5:1.
    /// </summary>
    internal static Color ChooseOnAccentInk(Color accent)
    {
        var white = ContrastRatio(OnAccentWhite, accent);
        var ink = ContrastRatio(OnAccentDarkInk, accent);
        if (Math.Max(white, ink) < 4.5)
        {
            return Colors.Black;
        }

        return white >= ink ? OnAccentWhite : OnAccentDarkInk;
    }

    internal static string GetReadableInkHex(string hex)
    {
        var color = ParseHexColor(hex);
        if (color is null)
        {
            return "#FFFFFF";
        }

        var ink = ChooseOnAccentInk(color.Value);
        if (ink == OnAccentWhite)
        {
            return "#FFFFFF";
        }

        return ink == Colors.Black ? "#000000" : "#0B0F14";
    }

    private static bool IsDarkSurfaceColor(Color color) => RelativeLuminance(color) < 0.35;

    private static Color EnsureContrast(Color color, Color background, double minRatio)
    {
        if (ContrastRatio(color, background) >= minRatio)
        {
            return color;
        }

        var target = ContrastRatio(OnAccentWhite, background) >= ContrastRatio(OnAccentDarkInk, background)
            ? OnAccentWhite
            : OnAccentDarkInk;

        for (var step = 1; step <= 20; step++)
        {
            var candidate = Mix(color, target, step * 0.05);
            if (ContrastRatio(candidate, background) >= minRatio)
            {
                return candidate;
            }
        }

        return target;
    }

    private static Color Mix(Color from, Color to, double amountOfTo)
    {
        var t = Math.Clamp(amountOfTo, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static double RelativeLuminance(Color color) =>
        0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);

    private static double Linearize(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var luminanceA = RelativeLuminance(a);
        var luminanceB = RelativeLuminance(b);
        var lighter = Math.Max(luminanceA, luminanceB);
        var darker = Math.Min(luminanceA, luminanceB);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// Finds the token dictionary that App.xaml merged at startup. Only dictionaries from this app's
    /// Themes folder qualify — WPF-UI ships its own "Light.xaml"/"Dark.xaml" dictionaries that must not be touched.
    /// </summary>
    private static ResourceDictionary? FindExistingThemeDictionary(Collection<ResourceDictionary> merged)
    {
        foreach (var dictionary in merged)
        {
            var source = dictionary.Source?.OriginalString;
            if (string.IsNullOrEmpty(source))
            {
                continue;
            }

            var isOurs = source.StartsWith("Themes/", StringComparison.OrdinalIgnoreCase)
                || source.Contains("/Keyline;component/Themes/", StringComparison.OrdinalIgnoreCase);
            if (!isOurs)
            {
                continue;
            }

            foreach (var file in ThemeFiles)
            {
                if (source.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)
                    || source.EndsWith("Themes/" + file, StringComparison.OrdinalIgnoreCase))
                {
                    return dictionary;
                }
            }
        }

        return null;
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // Only the System preference follows Windows; explicit coding themes keep their own palette and accent.
        if (_preference != ThemePreference.System)
        {
            return;
        }

        if (e.Category is not (UserPreferenceCategory.General
            or UserPreferenceCategory.Color
            or UserPreferenceCategory.VisualStyle
            or UserPreferenceCategory.Accessibility))
        {
            return;
        }

        var app = Application.Current;
        app?.Dispatcher.BeginInvoke(new Action(ApplyCore));
    }
}
