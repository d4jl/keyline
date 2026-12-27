using AutoClicker.Core.Models;

namespace AutoClicker.Input;

/// <summary>Monotonic time source used by the engine and its waiter.</summary>
internal interface IEngineClock
{
    /// <summary>Current timestamp in monotonic ticks.</summary>
    long GetTimestamp();

    /// <summary>Number of ticks per second.</summary>
    double Frequency { get; }
}

/// <summary>Real monotonic clock backed by <see cref="System.Diagnostics.Stopwatch"/>.</summary>
internal sealed class StopwatchClock : IEngineClock
{
    public static readonly StopwatchClock Instance = new();

    public long GetTimestamp() => System.Diagnostics.Stopwatch.GetTimestamp();

    public double Frequency => System.Diagnostics.Stopwatch.Frequency;
}

/// <summary>Precise, cancellation-aware waiting. Deadlines are expressed in <see cref="IEngineClock"/> ticks.</summary>
internal interface IPreciseWaiter : IDisposable
{
    /// <summary>
    /// Blocks until the clock reaches <paramref name="deadlineTimestamp"/>.
    /// Returns true when the deadline was reached, false when cancelled first.
    /// </summary>
    bool WaitUntil(long deadlineTimestamp, CancellationToken cancellationToken);

    /// <summary>
    /// Blocks for <paramref name="durationMs"/> milliseconds from now.
    /// Returns true when the duration elapsed, false when cancelled first.
    /// </summary>
    bool WaitFor(double durationMs, CancellationToken cancellationToken);
}

/// <summary>Injects synthetic keyboard and mouse input.</summary>
internal interface IInputInjector
{
    void KeyDown(int virtualKey, int scanCode);

    void KeyUp(int virtualKey, int scanCode);

    void MouseButtonDown(MouseButtonKind button);

    void MouseButtonUp(MouseButtonKind button);

    /// <summary>Moves the cursor to a virtual-desktop pixel coordinate.</summary>
    void MouseMoveAbsolute(int x, int y);

    void MouseWheel(int delta);

    CursorPoint GetCursorPosition();
}

/// <summary>Source of physical (non-injected) low-level input events.</summary>
internal interface IInputHook : IDisposable
{
    /// <summary>
    /// Raised on the hook thread for key transitions (including auto-repeat key downs).
    /// Arguments: virtual key, scan code, isDown, isInjected. The Windows hook never raises injected events;
    /// the flag lets other hook implementations mark them so the engine can ignore them defensively.
    /// </summary>
    event Action<int, int, bool, bool>? KeyChanged;

    /// <summary>Raised on the hook thread for mouse button transitions (button, isDown, isInjected).</summary>
    event Action<MouseButtonKind, bool, bool>? MouseButtonChanged;

    /// <summary>Raised on the hook thread for wheel rotation (delta, isInjected).</summary>
    event Action<int, bool>? Wheel;

    /// <summary>Starts listening. Must be called at most once.</summary>
    void Start();
}

internal static class ClockMath
{
    public static long MsToTicks(double milliseconds, double frequency)
    {
        if (double.IsNaN(milliseconds) || milliseconds <= 0)
        {
            return 0;
        }

        double ticks = milliseconds * frequency / 1000.0;
        if (double.IsInfinity(ticks) || ticks >= long.MaxValue / 2.0)
        {
            return long.MaxValue / 2;
        }

        return (long)Math.Round(ticks, MidpointRounding.AwayFromZero);
    }

    public static double TicksToMs(long ticks, double frequency) =>
        ticks <= 0 ? 0 : ticks * 1000.0 / frequency;
}
