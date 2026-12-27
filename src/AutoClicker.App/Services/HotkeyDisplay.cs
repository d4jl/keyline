using System.Windows.Input;
using AutoClicker.Core.Models;
using AutoClicker.Input;

namespace AutoClicker.App.Services;

/// <summary>Formatting helpers for hotkeys and keys with defensive fallbacks.</summary>
public static class HotkeyDisplay
{
    public static string Format(HotkeyBinding? binding)
    {
        if (binding is null)
        {
            return "Not set";
        }

        try
        {
            return HotkeyFormatter.Format(binding);
        }
        catch
        {
            return FallbackFormat(binding);
        }
    }

    public static string FormatKey(int virtualKey)
    {
        try
        {
            var text = HotkeyFormatter.FormatKey(virtualKey);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }
        catch
        {
            // Fall through to the local formatter.
        }

        return FallbackFormatKey(virtualKey);
    }

    public static string FormatMouseButton(MouseButtonKind button)
    {
        try
        {
            var text = HotkeyFormatter.FormatMouseButton(button);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }
        catch
        {
            // Fall through to the local formatter.
        }

        return FallbackMouse(button);
    }

    public static string FormatInputTarget(InputTargetKind kind, int code)
    {
        if (kind == InputTargetKind.MouseButton && Enum.IsDefined(typeof(MouseButtonKind), code))
        {
            return FormatMouseButton((MouseButtonKind)code);
        }

        return FormatKey(code);
    }

    private static string FallbackFormat(HotkeyBinding binding)
    {
        var mods = new List<string>(4);
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Control)) mods.Add("Ctrl");
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Alt)) mods.Add("Alt");
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Shift)) mods.Add("Shift");
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Windows)) mods.Add("Win");

        string key;
        if (binding.Kind == HotkeyKind.MouseButton && Enum.IsDefined(typeof(MouseButtonKind), binding.Code))
        {
            var buttonName = (MouseButtonKind)binding.Code switch
            {
                MouseButtonKind.Left => "Left",
                MouseButtonKind.Right => "Right",
                MouseButtonKind.Middle => "Middle",
                MouseButtonKind.X1 => "X1",
                MouseButtonKind.X2 => "X2",
                _ => binding.Code.ToString(),
            };
            key = "Mouse " + buttonName;
        }
        else
        {
            key = FallbackFormatKey(binding.Code);
        }

        return mods.Count == 0 ? key : string.Join("+", mods) + "+" + key;
    }

    private static string FallbackFormatKey(int virtualKey)
    {
        try
        {
            var key = KeyInterop.KeyFromVirtualKey(virtualKey);
            if (key != Key.None)
            {
                return key switch
                {
                    Key.Return => "Enter",
                    Key.Escape => "Esc",
                    Key.Back => "Backspace",
                    Key.Capital => "Caps Lock",
                    Key.Prior => "Page Up",
                    Key.Next => "Page Down",
                    Key.LWin or Key.RWin => "Win",
                    _ => key.ToString(),
                };
            }
        }
        catch
        {
            // Ignore and use the numeric fallback.
        }

        return $"Key 0x{virtualKey:X2}";
    }

    private static string FallbackMouse(MouseButtonKind button) => button switch
    {
        MouseButtonKind.Left => "Left mouse",
        MouseButtonKind.Right => "Right mouse",
        MouseButtonKind.Middle => "Middle mouse",
        MouseButtonKind.X1 => "Mouse X1",
        MouseButtonKind.X2 => "Mouse X2",
        _ => "Mouse",
    };
}
