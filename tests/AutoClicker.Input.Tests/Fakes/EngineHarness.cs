using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;

namespace AutoClicker.Input.Tests.Fakes;

/// <summary>Wires an AutomationEngine to fakes. Never creates real Windows hooks or SendInput calls.</summary>
internal sealed class EngineHarness : IDisposable
{
    public FakeTime Time { get; } = new();

    public FakeInjector Injector { get; } = new();

    public FakeHook Hook { get; } = new();

    public AutomationEngine Engine { get; }

    public List<EngineStatus> Statuses { get; } = new();

    public List<RecordingCompletedEventArgs> Recordings { get; } = new();

    public List<RecordingProgressEventArgs> ProgressEvents { get; } = new();

    public List<PointCapturedEventArgs> CapturedPoints { get; } = new();

    public List<string> EventOrder { get; } = new();

    public EngineHarness()
    {
        Engine = new AutomationEngine(Injector, Hook, Time, Time);
        Engine.StatusChanged += (_, status) =>
        {
            lock (Statuses)
            {
                Statuses.Add(status);
                EventOrder.Add("status:" + status.Activity);
            }
        };
        Engine.RecordingCompleted += (_, args) =>
        {
            lock (Recordings)
            {
                Recordings.Add(args);
                EventOrder.Add("recordingCompleted:" + args.Reason);
            }
        };
        Engine.RecordingProgress += (_, args) =>
        {
            lock (ProgressEvents)
            {
                ProgressEvents.Add(args);
                EventOrder.Add("progress");
            }
        };
        Engine.PointCaptured += (_, args) =>
        {
            lock (CapturedPoints)
            {
                CapturedPoints.Add(args);
            }
        };
    }

    public void Configure(ClickerConfig clicker, IEnumerable<MacroDefinition>? macros = null, HotkeySettings? hotkeys = null)
    {
        Engine.Configure(clicker, macros?.ToList() ?? new List<MacroDefinition>(), hotkeys ?? new HotkeySettings());
    }

    public void UseAutoClicker() => Engine.SetActiveWorkspace(WorkspaceTool.AutoClicker, null);

    public void UseMacro(string? selectedMacroId = null) => Engine.SetActiveWorkspace(WorkspaceTool.Macro, selectedMacroId);

    public void UseNone() => Engine.SetActiveWorkspace(WorkspaceTool.None, null);

    public List<RecordingProgressEventArgs> ProgressSnapshot()
    {
        lock (ProgressEvents)
        {
            return ProgressEvents.ToList();
        }
    }

    public int ProgressCount
    {
        get
        {
            lock (ProgressEvents)
            {
                return ProgressEvents.Count;
            }
        }
    }

    public List<RecordingCompletedEventArgs> RecordingSnapshot()
    {
        lock (Recordings)
        {
            return Recordings.ToList();
        }
    }

    public RecordingCompletedEventArgs SingleRecording()
    {
        lock (Recordings)
        {
            return Assert.Single(Recordings);
        }
    }

    public int StatusCount
    {
        get
        {
            lock (Statuses)
            {
                return Statuses.Count;
            }
        }
    }

    public List<EngineStatus> StatusSnapshot()
    {
        lock (Statuses)
        {
            return Statuses.ToList();
        }
    }

    public void Dispose()
    {
        Engine.Dispose();
    }
}

internal static class TestWait
{
    public static void Until(Func<bool> condition, int timeoutMs = 10_000, string? because = null)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(1);
        }

        if (condition())
        {
            return;
        }

        throw new Xunit.Sdk.XunitException("Condition was not met within " + timeoutMs + " ms" + (because is null ? "." : ": " + because));
    }

    public static void Status(EngineHarness harness, EngineActivity activity, int timeoutMs = 10_000)
    {
        Until(() => harness.Engine.Status.Activity == activity, timeoutMs, $"expected engine status {activity} but was {harness.Engine.Status.Activity} ({harness.Engine.Status.Message})");
    }
}
