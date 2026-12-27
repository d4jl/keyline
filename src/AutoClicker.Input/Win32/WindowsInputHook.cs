using System.ComponentModel;
using System.Runtime.InteropServices;
using AutoClicker.Core.Models;
using static AutoClicker.Input.Win32.NativeMethods;

namespace AutoClicker.Input.Win32;

/// <summary>
/// Passive global low-level keyboard and mouse hook hosted on its own message-loop thread.
/// Never swallows input, ignores injected events, and dispatches physical events quickly.
/// </summary>
internal sealed class WindowsInputHook : IInputHook
{
    private readonly object _lifecycleGate = new();
    private Thread? _thread;
    private uint _threadId;
    private ManualResetEventSlim? _ready;
    private Exception? _startError;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private bool _started;
    private bool _disposed;

    // Delegates must stay rooted for the lifetime of the hooks.
    private LowLevelHookProc? _hookProc;

    public event Action<int, int, bool, bool>? KeyChanged;

    public event Action<MouseButtonKind, bool, bool>? MouseButtonChanged;

    public event Action<int, bool>? Wheel;

    public void Start()
    {
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(WindowsInputHook));
            }

            if (_started)
            {
                return;
            }

            _started = true;
            _ready = new ManualResetEventSlim(false);
            _startError = null;
            _thread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Name = "AutoClicker.InputHook",
            };
            _thread.Start();
        }

        // Wait outside the lock so the hook thread can publish its result.
        if (!_ready!.Wait(5000))
        {
            throw new TimeoutException("Timed out while installing global input hooks.");
        }

        if (_startError != null)
        {
            throw new InvalidOperationException("Failed to install global input hooks: " + _startError.Message, _startError);
        }
    }

    private void HookThreadMain()
    {
        var ready = _ready!;
        try
        {
            _threadId = GetCurrentThreadId();
            _hookProc = HookCallback;
            IntPtr module = GetModuleHandleW(null);

            _keyboardHook = SetWindowsHookExW(WH_KEYBOARD_LL, _hookProc, module, 0);
            if (_keyboardHook == IntPtr.Zero)
            {
                _startError = new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_KEYBOARD_LL) failed.");
                ready.Set();
                return;
            }

            _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, _hookProc, module, 0);
            if (_mouseHook == IntPtr.Zero)
            {
                _startError = new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_MOUSE_LL) failed.");
                UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
                ready.Set();
                return;
            }

            ready.Set();

            // Message pump: the system delivers low-level hook callbacks on this thread.
            while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _startError ??= ex;
            try
            {
                ready.Set();
            }
            catch
            {
                // ignored
            }
        }
        finally
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }

            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                int message = wParam.ToInt32();
                switch (message)
                {
                    case WM_KEYDOWN:
                    case WM_SYSKEYDOWN:
                    case WM_KEYUP:
                    case WM_SYSKEYUP:
                    {
                        var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                        if ((info.flags & LLKHF_INJECTED) == 0)
                        {
                            bool isDown = message is WM_KEYDOWN or WM_SYSKEYDOWN;
                            KeyChanged?.Invoke((int)info.vkCode, (int)info.scanCode, isDown, false);
                        }

                        break;
                    }

                    case WM_LBUTTONDOWN:
                    case WM_LBUTTONUP:
                    case WM_RBUTTONDOWN:
                    case WM_RBUTTONUP:
                    case WM_MBUTTONDOWN:
                    case WM_MBUTTONUP:
                    case WM_XBUTTONDOWN:
                    case WM_XBUTTONUP:
                    case WM_MOUSEWHEEL:
                    {
                        var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                        if ((info.flags & LLMHF_INJECTED) == 0)
                        {
                            switch (message)
                            {
                                case WM_LBUTTONDOWN:
                                    MouseButtonChanged?.Invoke(MouseButtonKind.Left, true, false);
                                    break;
                                case WM_LBUTTONUP:
                                    MouseButtonChanged?.Invoke(MouseButtonKind.Left, false, false);
                                    break;
                                case WM_RBUTTONDOWN:
                                    MouseButtonChanged?.Invoke(MouseButtonKind.Right, true, false);
                                    break;
                                case WM_RBUTTONUP:
                                    MouseButtonChanged?.Invoke(MouseButtonKind.Right, false, false);
                                    break;
                                case WM_MBUTTONDOWN:
                                    MouseButtonChanged?.Invoke(MouseButtonKind.Middle, true, false);
                                    break;
                                case WM_MBUTTONUP:
                                    MouseButtonChanged?.Invoke(MouseButtonKind.Middle, false, false);
                                    break;
                                case WM_XBUTTONDOWN:
                                case WM_XBUTTONUP:
                                {
                                    uint xButton = (info.mouseData >> 16) & 0xFFFF;
                                    MouseButtonKind button = xButton == XBUTTON2 ? MouseButtonKind.X2 : MouseButtonKind.X1;
                                    if (xButton == XBUTTON1 || xButton == XBUTTON2)
                                    {
                                        MouseButtonChanged?.Invoke(button, message == WM_XBUTTONDOWN, false);
                                    }

                                    break;
                                }

                                case WM_MOUSEWHEEL:
                                {
                                    short delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                                    if (delta != 0)
                                    {
                                        Wheel?.Invoke(delta, false);
                                    }

                                    break;
                                }
                            }
                        }

                        break;
                    }
                }
            }
            catch
            {
                // Never let a managed exception escape into the native hook chain.
            }
        }

        // Passive hook: always pass the event along and never swallow it.
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            thread = _thread;
        }

        if (thread != null && thread.IsAlive)
        {
            // Ensure the message loop exists and ask it to quit.
            bool posted = false;
            for (int attempt = 0; attempt < 200 && thread.IsAlive; attempt++)
            {
                if (PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero))
                {
                    posted = true;
                    break;
                }

                Thread.Sleep(5);
            }

            if (posted)
            {
                thread.Join(2000);
            }

            if (thread.IsAlive)
            {
                thread.Join(500);
            }
        }

        // If the hook thread never exited, unhook from here as a last resort.
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        _ready?.Dispose();
        _ready = null;
        if (thread == null || !thread.IsAlive)
        {
            _hookProc = null;
        }
    }
}
