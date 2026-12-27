using System.Globalization;
using System.Windows.Data;

namespace AutoClicker.App.Services;

/// <summary>Uppercases the armed-tool badge text shown in the mini HUD's mono chip.</summary>
public sealed class HudUpperCaseConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text ? text.ToUpperInvariant() : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
