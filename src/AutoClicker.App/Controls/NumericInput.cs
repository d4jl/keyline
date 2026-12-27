using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AutoClicker.App.Controls;

/// <summary>Lightweight input filter for numeric text boxes (digits, optionally one decimal separator).</summary>
public static class NumericInput
{
    public static readonly DependencyProperty IsNumericProperty = DependencyProperty.RegisterAttached(
        "IsNumeric",
        typeof(bool),
        typeof(NumericInput),
        new PropertyMetadata(false, OnIsNumericChanged));

    public static readonly DependencyProperty AllowDecimalProperty = DependencyProperty.RegisterAttached(
        "AllowDecimal",
        typeof(bool),
        typeof(NumericInput),
        new PropertyMetadata(false));

    public static bool GetIsNumeric(DependencyObject element) => (bool)element.GetValue(IsNumericProperty);

    public static void SetIsNumeric(DependencyObject element, bool value) => element.SetValue(IsNumericProperty, value);

    public static bool GetAllowDecimal(DependencyObject element) => (bool)element.GetValue(AllowDecimalProperty);

    public static void SetAllowDecimal(DependencyObject element, bool value) => element.SetValue(AllowDecimalProperty, value);

    private static void OnIsNumericChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        if (e.NewValue is true)
        {
            box.PreviewTextInput += OnPreviewTextInput;
            DataObject.AddPastingHandler(box, OnPaste);
        }
        else
        {
            box.PreviewTextInput -= OnPreviewTextInput;
            DataObject.RemovePastingHandler(box, OnPaste);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        var proposed = Compose(box, e.Text, box.SelectionLength);
        e.Handled = !IsValid(proposed, GetAllowDecimal(box));
    }

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox box)
        {
            e.CancelCommand();
            return;
        }

        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText) && !e.DataObject.GetDataPresent(DataFormats.Text))
        {
            e.CancelCommand();
            return;
        }

        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string
            ?? e.DataObject.GetData(DataFormats.Text) as string
            ?? string.Empty;
        var proposed = Compose(box, text, box.SelectionLength);
        if (!IsValid(proposed, GetAllowDecimal(box)))
        {
            e.CancelCommand();
        }
    }

    private static string Compose(TextBox box, string inserted, int selectionLength)
    {
        var current = box.Text ?? string.Empty;
        var start = Math.Clamp(box.SelectionStart, 0, current.Length);
        var length = Math.Clamp(selectionLength, 0, current.Length - start);
        return current.Remove(start, length).Insert(start, inserted);
    }

    private static bool IsValid(string text, bool allowDecimal)
    {
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var seenSeparator = false;
        foreach (var ch in text)
        {
            if (char.IsDigit(ch))
            {
                continue;
            }

            if (allowDecimal && !seenSeparator && (ch.ToString() == separator || ch is '.' or ','))
            {
                seenSeparator = true;
                continue;
            }

            return false;
        }

        return true;
    }
}
