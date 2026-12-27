using System.ComponentModel;
using System.Runtime.InteropServices;
using AutoClicker.Core.Models;
using static AutoClicker.Input.Win32.NativeMethods;

namespace AutoClicker.Input.Win32;

/// <summary>
/// Injects synthetic keyboard and mouse input through the documented Win32 <c>SendInput</c> API.
/// Keyboard events are injected by hardware scan code where available.
/// </summary>
internal sealed class SendInputInjector : IInputInjector
{
    private static readonly int InputSize = Marshal.SizeOf<INPUT>();

    public void KeyDown(int virtualKey, int scanCode) => SendKey(virtualKey, scanCode, isUp: false);

    public void KeyUp(int virtualKey, int scanCode) => SendKey(virtualKey, scanCode, isUp: true);

    public void MouseButtonDown(MouseButtonKind button) => SendMouseButton(button, isDown: true);

    public void MouseButtonUp(MouseButtonKind button) => SendMouseButton(button, isDown: false);

    public void MouseWheel(int delta)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dx = 0;
        input.U.mi.dy = 0;
        input.U.mi.mouseData = unchecked((uint)delta);
        input.U.mi.dwFlags = MOUSEEVENTF_WHEEL;
        Send(input, $"mouse wheel ({delta})");
    }

    public void MouseMoveAbsolute(int x, int y)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (vw <= 0)
        {
            vw = 1;
        }

        if (vh <= 0)
        {
            vh = 1;
        }

        int nx = Normalize(x, vx, vw);
        int ny = Normalize(y, vy, vh);

        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dx = nx;
        input.U.mi.dy = ny;
        input.U.mi.mouseData = 0;
        input.U.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
        Send(input, $"mouse move to ({x}, {y})");
    }

    public CursorPoint GetCursorPosition()
    {
        if (!GetCursorPos(out POINT pt))
        {
            int err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"GetCursorPos failed: {new Win32Exception(err).Message}");
        }

        return new CursorPoint(pt.X, pt.Y);
    }

    private static int Normalize(int coordinate, int origin, int span)
    {
        if (span <= 1)
        {
            return 0;
        }

        double normalized = (coordinate - origin) * 65535.0 / (span - 1);
        if (normalized < 0)
        {
            normalized = 0;
        }
        else if (normalized > 65535)
        {
            normalized = 65535;
        }

        return (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
    }

    private static void SendKey(int virtualKey, int scanCode, bool isUp)
    {
        bool hasScan = scanCode is > 0 and <= 0xFF;
        int vk = virtualKey & 0xFFFF;
        if (!hasScan && vk == 0)
        {
            throw new InvalidOperationException("Cannot inject a key without a virtual-key code or scan code.");
        }

        var input = new INPUT { type = INPUT_KEYBOARD };
        uint flags = 0;
        if (IsExtendedKey(vk, scanCode))
        {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }

        if (isUp)
        {
            flags |= KEYEVENTF_KEYUP;
        }

        if (hasScan)
        {
            flags |= KEYEVENTF_SCANCODE;
            input.U.ki.wScan = (ushort)scanCode;
            input.U.ki.wVk = 0;
        }
        else
        {
            input.U.ki.wScan = 0;
            input.U.ki.wVk = (ushort)vk;
        }

        input.U.ki.dwFlags = flags;
        input.U.ki.time = 0;
        input.U.ki.dwExtraInfo = UIntPtr.Zero;
        Send(input, $"key {(isUp ? "up" : "down")} (vk=0x{vk:X2}, scan=0x{scanCode:X2})");
    }

    private static void SendMouseButton(MouseButtonKind button, bool isDown)
    {
        uint flags;
        uint data = 0;
        switch (button)
        {
            case MouseButtonKind.Left:
                flags = isDown ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP;
                break;
            case MouseButtonKind.Right:
                flags = isDown ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP;
                break;
            case MouseButtonKind.Middle:
                flags = isDown ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP;
                break;
            case MouseButtonKind.X1:
                flags = isDown ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP;
                data = XBUTTON1;
                break;
            case MouseButtonKind.X2:
                flags = isDown ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP;
                data = XBUTTON2;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(button), button, "Unsupported mouse button.");
        }

        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dx = 0;
        input.U.mi.dy = 0;
        input.U.mi.mouseData = data;
        input.U.mi.dwFlags = flags;
        Send(input, $"mouse {button} {(isDown ? "down" : "up")}");
    }

    private static void Send(INPUT input, string description)
    {
        var inputs = new[] { input };
        uint sent = SendInput(1, inputs, InputSize);
        if (sent != 1)
        {
            int err = Marshal.GetLastWin32Error();
            string win32Message;
            try
            {
                win32Message = new Win32Exception(err).Message;
            }
            catch
            {
                win32Message = "unknown error";
            }

            throw new Win32Exception(err, $"SendInput failed to inject {description}: sent {sent} of 1 event (Win32 error {err}: {win32Message}). The target window may be elevated or the desktop may be locked.");
        }
    }

    private static bool IsExtendedKey(int virtualKey, int scanCode)
    {
        // Scan codes with an E0 prefix in set 1 are the extended keys. A scan code above 0xFF
        // (already prefixed) is also treated as extended.
        if (scanCode > 0xFF)
        {
            return true;
        }

        return virtualKey switch
        {
            0xA3 => true, // Right Ctrl
            0xA5 => true, // Right Alt
            0x2D => true, // Insert
            0x2E => true, // Delete
            0x24 => true, // Home
            0x23 => true, // End
            0x21 => true, // Page Up
            0x22 => true, // Page Down
            0x25 => true, // Left arrow
            0x26 => true, // Up arrow
            0x27 => true, // Right arrow
            0x28 => true, // Down arrow
            0x90 => true, // Num Lock
            0x2C => true, // Print Screen
            0x6F => true, // NumPad Divide
            0x5B => true, // Left Windows
            0x5C => true, // Right Windows
            0x5D => true, // Applications
            _ => false,
        };
    }
}
