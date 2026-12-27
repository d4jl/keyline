using System.Diagnostics;
using AutoClicker.Input;
using AutoClicker.Input.Win32;

namespace AutoClicker.Input.Tests;

[CollectionDefinition("RealTiming", DisableParallelization = true)]
public sealed class RealTimingCollection
{
}

/// <summary>
/// Runs in its own non-parallel collection so other tests' worker threads do not steal CPU from
/// the real-time waiter accuracy assertions. The hardware timing accuracy test is tagged
/// RealTiming and excluded from shared CI runners, where preemption can exceed 1 ms.
/// </summary>
[Collection("RealTiming")]
public class PreciseWaiterTests
{
    [Fact]
    [Trait("Category", "RealTiming")]
    public void WaitUntil_MeetsAccuracyTarget_WithNoCumulativeDrift()
    {
        var clock = new StopwatchClock();
        using var waiter = new HighResolutionWaiter(clock);

        const int ticks = 30;
        const double intervalMs = 20.0;
        long start = clock.GetTimestamp();
        long intervalTicks = (long)Math.Round(intervalMs * clock.Frequency / 1000.0, MidpointRounding.AwayFromZero);

        var latenessMs = new List<double>(ticks);
        long lastActual = start;
        for (int k = 1; k <= ticks; k++)
        {
            long deadline = start + k * intervalTicks;
            bool reached = waiter.WaitUntil(deadline, CancellationToken.None);
            Assert.True(reached);
            long actual = clock.GetTimestamp();
            lastActual = actual;
            double lateMs = (actual - deadline) * 1000.0 / clock.Frequency;
            latenessMs.Add(Math.Max(0, lateMs));
        }

        double meanLateness = latenessMs.Average();
        double finalLateness = latenessMs[^1];
        // Use the same timestamp sample as the lateness measurement so a preemption between
        // two clock reads cannot skew the total elapsed check.
        double totalMs = (lastActual - start) * 1000.0 / clock.Frequency;

        // Target: mean error within max(1 ms, 2% of interval) = 1 ms for 20 ms.
        Assert.True(meanLateness <= 1.0, $"Mean lateness was {meanLateness:F3} ms over {ticks} x {intervalMs} ms ticks ({string.Join(", ", latenessMs.Select(x => x.ToString("F2")))}).");
        // No cumulative drift: the final deadline (600 ms) is hit within a small constant bound.
        Assert.True(finalLateness <= 5.0, $"Final lateness was {finalLateness:F3} ms; total elapsed {totalMs:F1} ms.");
        Assert.InRange(totalMs, ticks * intervalMs - 1.0, ticks * intervalMs + 10.0);
    }

    [Fact]
    public async Task WaitFor_Cancellation_ReturnsPromptly()
    {
        var clock = new StopwatchClock();
        using var waiter = new HighResolutionWaiter(clock);
        using var cts = new CancellationTokenSource();

        var sw = Stopwatch.StartNew();
        var cancelTask = Task.Run(async () =>
        {
            await Task.Delay(30);
            cts.Cancel();
        });

        bool reached = waiter.WaitFor(10_000, cts.Token);
        sw.Stop();
        await cancelTask;

        Assert.False(reached);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"Cancellation took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void WaitFor_ZeroOrNegativeDuration_ReturnsImmediately()
    {
        var clock = new StopwatchClock();
        using var waiter = new HighResolutionWaiter(clock);
        Assert.True(waiter.WaitFor(0, CancellationToken.None));
        Assert.True(waiter.WaitFor(-5, CancellationToken.None));
    }

    [Fact]
    public void WaitUntil_AlreadyPassedDeadline_ReturnsImmediately()
    {
        var clock = new StopwatchClock();
        using var waiter = new HighResolutionWaiter(clock);
        Assert.True(waiter.WaitUntil(clock.GetTimestamp() - 10, CancellationToken.None));
        Assert.False(waiter.WaitFor(1000, new CancellationToken(canceled: true)));
    }
}
