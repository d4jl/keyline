using AutoClicker.Core.Models;
using AutoClicker.Input;

namespace AutoClicker.Input.Tests.Fakes;

/// <summary>Test hook source. Tests raise physical (or flagged injected) events directly; no real hooks are installed.</summary>
internal sealed class FakeHook : IInputHook
{
    public event Action<int, int, bool, bool>? KeyChanged;

    public event Action<MouseButtonKind, bool, bool>? MouseButtonChanged;

    public event Action<int, bool>? Wheel;

    public int StartCount { get; private set; }

    public int DisposeCount { get; private set; }

    public bool Started { get; private set; }

    public bool Disposed { get; private set; }

    public void Start()
    {
        StartCount++;
        Started = true;
    }

    public void Dispose()
    {
        DisposeCount++;
        Disposed = true;
    }

    public void RaiseKeyDown(int vk, int scan = 0, bool injected = false) => KeyChanged?.Invoke(vk, scan, true, injected);

    public void RaiseKeyUp(int vk, int scan = 0, bool injected = false) => KeyChanged?.Invoke(vk, scan, false, injected);

    public void RaiseKeyTap(int vk, int scan = 0)
    {
        RaiseKeyDown(vk, scan);
        RaiseKeyUp(vk, scan);
    }

    public void RaiseMouseDown(MouseButtonKind button, bool injected = false) => MouseButtonChanged?.Invoke(button, true, injected);

    public void RaiseMouseUp(MouseButtonKind button, bool injected = false) => MouseButtonChanged?.Invoke(button, false, injected);

    public void RaiseMouseTap(MouseButtonKind button)
    {
        RaiseMouseDown(button);
        RaiseMouseUp(button);
    }

    public void RaiseWheel(int delta, bool injected = false) => Wheel?.Invoke(delta, injected);

    public void RaiseInjectedKeyTap(int vk, int scan = 0)
    {
        RaiseKeyDown(vk, scan, injected: true);
        RaiseKeyUp(vk, scan, injected: true);
    }

    public void RaiseInjectedMouseTap(MouseButtonKind button)
    {
        RaiseMouseDown(button, injected: true);
        RaiseMouseUp(button, injected: true);
    }
}
