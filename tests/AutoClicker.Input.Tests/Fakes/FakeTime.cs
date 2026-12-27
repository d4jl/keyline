using AutoClicker.Input;

namespace AutoClicker.Input.Tests.Fakes;

/// <summary>
/// Deterministic virtual clock and waiter. Time only moves when a test calls AdvanceBy / AdvanceToMs.
/// No real timers or sleeps are involved in scheduling; tests drive the engine tick by tick.
/// </summary>
internal sealed class FakeTime : IEngineClock, IPreciseWaiter
{
    public const double TicksPerSecond = 10_000_000.0;
    public const long TicksPerMs = 10_000;

    private readonly object _gate = new();
    private long _nowTicks;
    private long _epoch;
    private readonly List<Waiter> _waiters = new();
    private bool _disposed;

    private sealed class Waiter
    {
        public long Epoch;

        public bool Parked;
    }

    public double Frequency => TicksPerSecond;

    public bool Disposed
    {
        get
        {
            lock (_gate)
            {
                return _disposed;
            }
        }
    }

    public double NowMs
    {
        get
        {
            lock (_gate)
            {
                return _nowTicks / (double)TicksPerMs;
            }
        }
    }

    public static long MsToTicks(double ms) => (long)Math.Round(ms * TicksPerMs, MidpointRounding.AwayFromZero);

    public long GetTimestamp()
    {
        lock (_gate)
        {
            return _nowTicks;
        }
    }

    public bool WaitUntil(long deadlineTimestamp, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return false;
        }

        CancellationTokenRegistration registration = default;
        if (ct.CanBeCanceled)
        {
            registration = ct.Register(
                static state =>
                {
                    var self = (FakeTime)state!;
                    lock (self._gate)
                    {
                        Monitor.PulseAll(self._gate);
                    }
                },
                this);
        }

        try
        {
            lock (_gate)
            {
                var waiter = new Waiter { Epoch = _epoch };
                _waiters.Add(waiter);
                try
                {
                    while (_nowTicks < deadlineTimestamp && !ct.IsCancellationRequested)
                    {
                        waiter.Epoch = _epoch;
                        waiter.Parked = true;
                        Monitor.PulseAll(_gate);
                        Monitor.Wait(_gate);
                        waiter.Parked = false;
                        waiter.Epoch = _epoch;
                        Monitor.PulseAll(_gate);
                    }

                    return _nowTicks >= deadlineTimestamp;
                }
                finally
                {
                    waiter.Parked = false;
                    waiter.Epoch = _epoch;
                    _waiters.Remove(waiter);
                    Monitor.PulseAll(_gate);
                }
            }
        }
        finally
        {
            registration.Dispose();
        }
    }

    public bool WaitFor(double durationMs, CancellationToken ct)
    {
        long deadline = GetTimestamp() + MsToTicks(Math.Max(0, durationMs));
        return WaitUntil(deadline, ct);
    }

    /// <summary>
    /// Advances virtual time without waiting for workers to settle. Safe to call from worker threads
    /// (for example from a fake injector callback simulating a slow operation).
    /// </summary>
    public void AdvanceBy(double milliseconds)
    {
        lock (_gate)
        {
            _nowTicks += MsToTicks(milliseconds);
            _epoch++;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Advances virtual time to <paramref name="milliseconds"/> (absolute) and waits until every thread
    /// currently parked in a wait has observed the new time. Workers may still be executing synchronous
    /// work after waking; use <see cref="TestWait.Until"/> to wait for the resulting effects.
    /// </summary>
    public void AdvanceToMs(double milliseconds)
    {
        lock (_gate)
        {
            long target = MsToTicks(milliseconds);
            if (target < _nowTicks)
            {
                throw new InvalidOperationException($"FakeTime cannot move backwards ({milliseconds} ms < {_nowTicks / (double)TicksPerMs} ms).");
            }

            _nowTicks = target;
            _epoch++;
            Monitor.PulseAll(_gate);

            long deadline = Environment.TickCount64 + 10_000;
            while (_waiters.Any(w => w.Epoch < _epoch))
            {
                int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
                if (remaining == 0 || !Monitor.Wait(_gate, remaining))
                {
                    throw new TimeoutException("FakeTime: a waiting worker did not observe the time advance.");
                }
            }
        }
    }

    /// <summary>
    /// Blocks until some worker thread is parked inside a wait. Useful before advancing time so
    /// relative waits (which compute their deadline when the worker reaches them) are deterministic.
    /// </summary>
    public void WaitUntilParked(int timeoutMs = 10_000)
    {
        lock (_gate)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            while (!_waiters.Any(w => w.Parked))
            {
                int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
                if (remaining == 0 || !Monitor.Wait(_gate, remaining))
                {
                    throw new TimeoutException("FakeTime: no worker became parked in a wait.");
                }
            }
        }
    }

    /// <summary>True when at least one worker is currently parked in a wait.</summary>
    public bool HasParkedWaiter
    {
        get
        {
            lock (_gate)
            {
                return _waiters.Any(w => w.Parked);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Monitor.PulseAll(_gate);
        }
    }
}
