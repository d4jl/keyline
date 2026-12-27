using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Core.Models;

namespace AutoClicker.App.Controls;

/// <summary>
/// Reusable hotkey capture field. Click (or press Enter/Space) to start listening, then press a key or
/// mouse button L/R/M/X1/X2 with optional Ctrl/Alt/Shift/Win. Esc cancels, Delete/Backspace clears when
/// the slot allows it, and a visible Reset button clears a bound clearable slot without entering capture.
/// Global engine hotkeys are suspended for the duration of the capture.
/// </summary>
public partial class HotkeyCaptureBox : UserControl
{
    public static readonly DependencyProperty SlotProperty = DependencyProperty.Register(
        nameof(Slot),
        typeof(HotkeySlotViewModel),
        typeof(HotkeyCaptureBox),
        new PropertyMetadata(null, OnSlotChanged));

    private bool _capturing;
    private bool _swallowMouseUp;
    private long _lastMouseCompleteTicks;
    private HotkeyModifiers _pendingMods;
    private HotkeySlotViewModel? _subscribed;

    public HotkeyCaptureBox()
    {
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            if (_capturing)
            {
                CancelCapture();
            }
        };
        CaptureButton.LostKeyboardFocus += (_, _) =>
        {
            if (!_capturing)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_capturing && !CaptureButton.IsKeyboardFocusWithin)
                {
                    CancelCapture();
                }
            }));
        };
    }

    public HotkeySlotViewModel? Slot
    {
        get => (HotkeySlotViewModel?)GetValue(SlotProperty);
        set => SetValue(SlotProperty, value);
    }

    private static void OnSlotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (HotkeyCaptureBox)d;
        if (box._capturing)
        {
            box.CancelCapture();
        }

        if (box._subscribed is not null)
        {
            box._subscribed.PropertyChanged -= box.OnSlotPropertyChanged;
        }

        box._subscribed = e.NewValue as HotkeySlotViewModel;
        if (box._subscribed is not null)
        {
            box._subscribed.PropertyChanged += box.OnSlotPropertyChanged;
        }

        box.UpdateDisplay();
    }

    private void OnSlotPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_capturing)
        {
            UpdateDisplay();
        }
    }

    private void CaptureButton_Click(object sender, RoutedEventArgs e)
    {
        // A mouse button that just completed a capture can also raise Click; ignore that ghost click.
        if (Environment.TickCount64 - _lastMouseCompleteTicks < 250)
        {
            return;
        }

        if (_capturing)
        {
            return;
        }

        StartCapture();
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_capturing || Slot is not { AllowClear: true } slot)
        {
            return;
        }

        // Reset = clear the binding (the slot validates conflicts and refreshes its display/notifications).
        slot.ClearError();
        slot.TryApply(null);
        UpdateDisplay();
    }

    private void StartCapture()
    {
        if (Slot is null || _capturing)
        {
            return;
        }

        _capturing = true;
        _pendingMods = HotkeyModifiers.None;
        _swallowMouseUp = false;
        Slot.ClearError();

        HotkeyCaptureScope.Enter();

        UpdateDisplay();
        CaptureButton.Focus();
        Keyboard.Focus(CaptureButton);

        if (!Mouse.Capture(CaptureButton, CaptureMode.Element))
        {
            Mouse.Capture(this, CaptureMode.SubTree);
        }
    }

    private void CancelCapture()
    {
        if (!_capturing)
        {
            return;
        }

        EndCapture(fromMouse: false);
    }

    private void EndCapture(bool fromMouse)
    {
        if (!_capturing)
        {
            return;
        }

        _capturing = false;
        _pendingMods = HotkeyModifiers.None;

        if (fromMouse)
        {
            _swallowMouseUp = true;
            _lastMouseCompleteTicks = Environment.TickCount64;
        }

        if (Mouse.Captured == CaptureButton || Mouse.Captured == this)
        {
            Mouse.Capture(null);
        }

        HotkeyCaptureScope.Exit();
        UpdateDisplay();
    }

    private void CompleteCapture(HotkeyBinding? candidate, bool fromMouse)
    {
        if (!_capturing)
        {
            return;
        }

        EndCapture(fromMouse);
        Slot?.TryApply(candidate);
        UpdateDisplay();
    }

    private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturing)
        {
            return;
        }

        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            CancelCapture();
            return;
        }

        if (IsModifierKey(key))
        {
            UpdatePendingDisplay();
            return;
        }

        if (key is Key.Delete or Key.Back)
        {
            CompleteCapture(null, fromMouse: false);
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0 || IsModifierKey(key))
        {
            return;
        }

        var candidate = new HotkeyBinding(HotkeyKind.Key, virtualKey, CurrentModifiers());
        CompleteCapture(candidate, fromMouse: false);
    }

    private void Root_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (_capturing)
        {
            e.Handled = true;
        }
    }

    private void Root_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_capturing)
        {
            return;
        }

        e.Handled = true;

        MouseButtonKind kind;
        switch (e.ChangedButton)
        {
            case MouseButton.Left:
                kind = MouseButtonKind.Left;
                break;
            case MouseButton.Right:
                kind = MouseButtonKind.Right;
                break;
            case MouseButton.Middle:
                kind = MouseButtonKind.Middle;
                break;
            case MouseButton.XButton1:
                kind = MouseButtonKind.X1;
                break;
            case MouseButton.XButton2:
                kind = MouseButtonKind.X2;
                break;
            default:
                return;
        }

        var candidate = HotkeyDefaults.Mouse(kind, CurrentModifiers());
        CompleteCapture(candidate, fromMouse: true);
    }

    private void Root_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_capturing || _swallowMouseUp)
        {
            _swallowMouseUp = false;
            e.Handled = true;
        }
    }

    private void Root_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_capturing)
        {
            e.Handled = true;
        }
    }

    private void UpdatePendingDisplay()
    {
        _pendingMods = CurrentModifiers();
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        if (_capturing)
        {
            DisplayTextBlock.Text = _pendingMods != HotkeyModifiers.None
                ? FormatModifiers(_pendingMods) + " + …"
                : "Press a key or mouse button…";
            DisplayTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "App.TextPrimary");
            CaptureButton.Tag = "on";
        }
        else
        {
            var slot = Slot;
            var bound = slot?.IsBound ?? false;
            DisplayTextBlock.Text = slot is null ? "Not set" : (bound ? slot.DisplayText : "Not set");
            DisplayTextBlock.SetResourceReference(
                TextBlock.ForegroundProperty,
                bound ? "App.TextPrimary" : "App.TextSecondary");
            CaptureButton.Tag = null;
        }

        var error = Slot?.Error;
        var hasError = !string.IsNullOrWhiteSpace(error);
        ErrorTextBlock.Text = hasError ? error : string.Empty;
        ErrorTextBlock.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;

        var name = Slot?.Title ?? "Hotkey";
        var value = _capturing ? "capturing" : (Slot?.DisplayText ?? "Not set");
        var canReset = !_capturing && Slot is { AllowClear: true, IsBound: true };
        ResetButton.Visibility = canReset ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(ResetButton, $"Reset {name}");
        AutomationProperties.SetHelpText(ResetButton, $"Clear {name} and set it to Not set.");

        AutomationProperties.SetName(CaptureButton, $"{name}: {value}. Press Enter or Space to change.");
        AutomationProperties.SetHelpText(
            CaptureButton,
            hasError ? error! : (Slot?.Description ?? "Click, then press a key or mouse button. Esc cancels and Delete clears."));
    }

    private static string FormatModifiers(HotkeyModifiers modifiers)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    private static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl
        or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift
        or Key.LWin or Key.RWin;

    private static HotkeyModifiers CurrentModifiers()
    {
        var mods = HotkeyModifiers.None;
        var keyboard = Keyboard.Modifiers;
        if ((keyboard & ModifierKeys.Control) != 0) mods |= HotkeyModifiers.Control;
        if ((keyboard & ModifierKeys.Alt) != 0) mods |= HotkeyModifiers.Alt;
        if ((keyboard & ModifierKeys.Shift) != 0) mods |= HotkeyModifiers.Shift;
        if ((keyboard & ModifierKeys.Windows) != 0) mods |= HotkeyModifiers.Windows;

        // The OS often swallows the Windows key before WPF sees it; query the async key state as a fallback.
        if (!mods.HasFlag(HotkeyModifiers.Windows) && (IsKeyDown(0x5B) || IsKeyDown(0x5C)))
        {
            mods |= HotkeyModifiers.Windows;
        }

        return mods;
    }

    private static bool IsKeyDown(int virtualKey)
    {
        try
        {
            return (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
