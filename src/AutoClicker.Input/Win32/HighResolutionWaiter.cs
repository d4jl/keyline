using System.Runtime.InteropServices;
using static AutoClicker.Input.Win32.NativeMethods;

namespace AutoClicker.Input.Win32;

/// <summary>
/// Precise cancellation-aware waiter built on a high-resolution waitable timer plus a short
/// clock-driven spin at the end of each wait. Falls back to a standard waitable timer (and
/// ultimately to coarse sleeping) when the high-resolution timer is unavailable.
/// </summary>
internal sealed class HighResolutionWaiter : IPreciseWaiter
{
    // Spin for the final stretch instead of paying timer wake-up latency.
    private const double SpinThresholdMs = 1.5;

    private readonly IEngineClock _clock;
    private readonly object _timerGate = new();
    private IntPtr _timerHandle;
    private bool _highResolution;
    private bool _disposed;

    public HighResolutionWaiter(IEngineClock clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        CreateTimer();
    }

    internal bool IsHighResolution => _highResolution;

    private void CreateTimer()
    {
        // Windows 10 1803+: high-resolution waitable timer.
        _timerHandle = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (_timerHandle != IntPtr.Zero)
        {
            _highResolution = true;
            return;
        }

        // Fallback: ordinary waitable timer.
        _timerHandle = CreateWaitableTimerExW(IntPtr.Zero, null, 0, TIMER_ALL_ACCESS);
        if (_timerHandle == IntPtr.Zero)
        {
            _timerHandle = CreateWaitableTimerW(IntPtr.Zero, false, null);
        }
    }

    public bool WaitFor(double durationMs, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (durationMs <= 0)
        {
            return true;
        }

        long deadline = _clock.GetTimestamp() + ClockMath.MsToTicks(durationMs, _clock.Frequency);
        return WaitUntil(deadline, cancellationToken);
    }

    public bool WaitUntil(long deadlineTimestamp, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        double frequency = _clock.Frequency;
        var spinner = new SpinWait();

        while (true)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            long now = _clock.GetTimestamp();
            if (now >= deadlineTimestamp)
            {
                return true;
            }

            double remainingMs = (deadlineTimestamp - now) * 1000.0 / frequency;
            if (remainingMs <= SpinThresholdMs)
            {
                // Final short spin for sub-millisecond accuracy.
                while (true)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return false;
                    }

                    if (_clock.GetTimestamp() >= deadlineTimestamp)
                    {
                        return true;
                    }

                    spinner.SpinOnce(sleep1Threshold: -1);
                }
            }

            if (_timerHandle == IntPtr.Zero)
            {
                // Very unlikely fallback: coarse sleep with cancellation.
                int sleepMs = (int)Math.Clamp(remainingMs - SpinThresholdMs, 1, 50);
                if (cancellationToken.WaitHandle.WaitOne(sleepMs))
                {
                    return false;
                }

                continue;
            }

            lock (_timerGate)
            {
                if (_disposed)
                {
                    return false;
                }

                // Arm the timer slightly before the deadline and spin for the remainder.
                double timerMs = Math.Max(0.1, remainingMs - SpinThresholdMs * 0.75);
                long dueTime100ns = -(long)Math.Max(1.0, Math.Round(timerMs * 10000.0));
                if (!SetWaitableTimer(_timerHandle, ref dueTime100ns, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    // Timer failed; fall back to a brief sleep.
                    cancellationToken.WaitHandle.WaitOne(1);
                    continue;
                }

                var handles = new[]
                {
                    _timerHandle,
                    cancellationToken.WaitHandle.SafeWaitHandle.DangerousGetHandle(),
                };

                uint result = WaitForMultipleObjects(2, handles, false, INFINITE);
                if (result == WAIT_OBJECT_0 + 1)
                {
                    // Cancelled: disarm the timer before reusing it.
                    CancelWaitableTimer(_timerHandle);
                    return false;
                }

                if (result == WAIT_FAILED || result == WAIT_TIMEOUT)
                {
                    CancelWaitableTimer(_timerHandle);
                    cancellationToken.WaitHandle.WaitOne(1);
                }

                // Timer signaled or wait failed: loop, re-read the clock, and spin if close.
            }
        }
    }

    public void Dispose()
    {
        lock (_timerGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_timerHandle != IntPtr.Zero)
            {
                CancelWaitableTimer(_timerHandle);
                CloseHandle(_timerHandle);
                _timerHandle = IntPtr.Zero;
            }
        }
    }
}
