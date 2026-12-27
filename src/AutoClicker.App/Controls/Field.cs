using System.Windows;

namespace AutoClicker.App.Controls;

/// <summary>Attached properties that put input controls into their validation-error visual state.</summary>
public static class Field
{
    public static readonly DependencyProperty HasErrorProperty = DependencyProperty.RegisterAttached(
        "HasError",
        typeof(bool),
        typeof(Field),
        new FrameworkPropertyMetadata(false));

    public static bool GetHasError(DependencyObject element) => (bool)element.GetValue(HasErrorProperty);

    public static void SetHasError(DependencyObject element, bool value) => element.SetValue(HasErrorProperty, value);
}
