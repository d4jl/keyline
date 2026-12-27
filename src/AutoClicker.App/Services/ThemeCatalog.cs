using System.Windows;
using System.Windows.Media;
using AutoClicker.Core.Models;
using Wpf.Ui.Appearance;

namespace AutoClicker.App.Services;

/// <summary>Preview palette for the Settings palette inset and theme dropdown swatches (display data only).</summary>
public sealed record ThemePaletteInfo(string Canvas, string Surface, string Text, string Accent, string Secondary);

/// <summary>One curated custom accent preset shown as a chip in Settings → Appearance.</summary>
public sealed record AccentPreset(string Name, string Hex);

/// <summary>Names, badges and preview palettes for the ten themes. The real tokens live in Themes/*.xaml.</summary>
public static class ThemeCatalog
{
    public static readonly IReadOnlyList<ThemePreference> Order = new[]
    {
        ThemePreference.System,
        ThemePreference.Light,
        ThemePreference.Dark,
        ThemePreference.Nord,
        ThemePreference.Dracula,
        ThemePreference.Monokai,
        ThemePreference.TokyoNight,
        ThemePreference.CatppuccinMocha,
        ThemePreference.Gruvbox,
        ThemePreference.SolarizedLight,
    };

    public static string GetName(ThemePreference preference) => preference switch
    {
        ThemePreference.System => "System",
        ThemePreference.Light => "Light",
        ThemePreference.Dark => "Dark",
        ThemePreference.Nord => "Nord",
        ThemePreference.Dracula => "Dracula",
        ThemePreference.Monokai => "Monokai",
        ThemePreference.TokyoNight => "Tokyo Night",
        ThemePreference.CatppuccinMocha => "Catppuccin Mocha",
        ThemePreference.Gruvbox => "Gruvbox",
        ThemePreference.SolarizedLight => "Solarized Light",
        _ => preference.ToString(),
    };

    public static string GetBadge(ThemePreference preference) => preference switch
    {
        ThemePreference.System => "Follows Windows",
        ThemePreference.Light => "Light",
        ThemePreference.Dark => "Dark",
        ThemePreference.SolarizedLight => "Coding · Light",
        _ => "Coding · Dark",
    };

    /// <summary>Curated accent colours offered next to "Theme default" in Settings → Appearance.</summary>
    public static readonly IReadOnlyList<AccentPreset> AccentPresets = new[]
    {
        new AccentPreset("Workbench Blue", "#4F8CFF"),
        new AccentPreset("Sky", "#38BDF8"),
        new AccentPreset("Cyan", "#22D3EE"),
        new AccentPreset("Teal", "#2DD4BF"),
        new AccentPreset("Lime", "#A3E635"),
        new AccentPreset("Amber", "#F5B942"),
        new AccentPreset("Coral", "#FF6B5E"),
        new AccentPreset("Rose", "#FB7185"),
        new AccentPreset("Violet", "#8B5CF6"),
    };

    public static bool IsCodingTheme(ThemePreference preference) =>
        preference is not (ThemePreference.System or ThemePreference.Light or ThemePreference.Dark);

    public static bool IsSystemDark()
    {
        try
        {
            return ApplicationThemeManager.GetSystemTheme() is SystemTheme.Dark or SystemTheme.HCBlack;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves the palette shown in previews. System follows the current Windows base and accent.
    /// When <paramref name="accentOverride"/> is a valid #RRGGBB value, the preview's Accent reflects the override.
    /// </summary>
    public static ThemePaletteInfo ResolvePalette(ThemePreference preference, string? accentOverride = null)
    {
        var palette = ResolveThemePalette(preference);
        var normalized = ThemeService.NormalizeAccentOverride(accentOverride);
        return normalized is null ? palette : palette with { Accent = normalized };
    }

    private static ThemePaletteInfo ResolveThemePalette(ThemePreference preference)
    {
        switch (preference)
        {
            case ThemePreference.System:
                return IsSystemDark() ? ResolveBasePalette(dark: true) : ResolveBasePalette(dark: false);
            case ThemePreference.Light:
                return ResolveBasePalette(dark: false);
            case ThemePreference.Dark:
                return ResolveBasePalette(dark: true);
            case ThemePreference.Nord:
                return new ThemePaletteInfo("#2E3440", "#343B49", "#ECEFF4", "#88C0D0", "#A3BE8C");
            case ThemePreference.Dracula:
                return new ThemePaletteInfo("#282A36", "#30323F", "#F8F8F2", "#BD93F9", "#FF79C6");
            case ThemePreference.Monokai:
                return new ThemePaletteInfo("#272822", "#2E2F2A", "#F8F8F2", "#A6E22E", "#F92672");
            case ThemePreference.TokyoNight:
                return new ThemePaletteInfo("#1A1B26", "#1F2335", "#C0CAF5", "#7AA2F7", "#BB9AF7");
            case ThemePreference.CatppuccinMocha:
                return new ThemePaletteInfo("#1E1E2E", "#313244", "#CDD6F4", "#89B4FA", "#CBA6F7");
            case ThemePreference.Gruvbox:
                return new ThemePaletteInfo("#282828", "#32302F", "#EBDBB2", "#FABD2F", "#B8BB26");
            case ThemePreference.SolarizedLight:
                return new ThemePaletteInfo("#F4EEDC", "#FDF6E3", "#586E75", "#1F7ABE", "#859900");
            default:
                return ResolveBasePalette(dark: true);
        }
    }

    private static ThemePaletteInfo ResolveBasePalette(bool dark)
    {
        var accent = ReadCurrentAccentHex(dark);
        return dark
            ? new ThemePaletteInfo("#0D1117", "#131922", "#E6EDF3", accent, "#58A6FF")
            : new ThemePaletteInfo("#F6F8FA", "#FFFFFF", "#1F2328", accent, "#0969DA");
    }

    private static string ReadCurrentAccentHex(bool dark)
    {
        try
        {
            if (Application.Current?.TryFindResource("AccentFillColorDefaultBrush") is SolidColorBrush brush)
            {
                return ToHex(brush.Color);
            }
        }
        catch
        {
            // Fall through to the default accent preview.
        }

        return dark ? "#4CC2FF" : "#0067B8";
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>Readable foreground for a check/icon drawn on top of the given swatch colour (#FFFFFF or #0B0F14).</summary>
    public static string GetReadableInkHex(string hex) => ThemeService.GetReadableInkHex(hex);

    public static Brush CreateBrush(string hex)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        catch
        {
            var fallback = new SolidColorBrush(Colors.Gray);
            fallback.Freeze();
            return fallback;
        }
    }
}
