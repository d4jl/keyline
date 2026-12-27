using AutoClicker.Core.Models;
using AutoClicker.Input;

namespace AutoClicker.Input.Tests.Fakes;

internal enum FakeInputKind
{
    KeyDown,
    KeyUp,
    MouseDown,
    MouseUp,
    MouseMove,
    Wheel,
}

internal sealed record FakeInput(FakeInputKind Kind, int Code = 0, int ScanCode = 0, int X = 0, int Y = 0, int Delta = 0);

/// <summary>Records every synthetic input call instead of calling SendInput.</summary>
internal sealed class FakeInjector : IInputInjector
{
    private readonly object _sync = new();
    private readonly List<FakeInput> _events = new();
    private int _cursorReads;

    public CursorPoint Cursor { get; set; } = new(100, 200);

    /// <summary>Return an exception to make the next call fail after it has been logged.</summary>
    public Func<FakeInput, Exception?>? Failure { get; set; }

    /// <summary>Invoked after an input has been logged (e.g. to advance FakeTime and simulate a slow call).</summary>
    public Action<FakeInput>? AfterInject { get; set; }

    public int CursorReads
    {
        get
        {
            lock (_sync)
            {
                return _cursorReads;
            }
        }
    }

    public IReadOnlyList<FakeInput> Events
    {
        get
        {
            lock (_sync)
            {
                return _events.ToList();
            }
        }
    }

    public int Count(FakeInputKind kind) => Events.Count(e => e.Kind == kind);

    public int CountDown(FakeInputKind downKind)
    {
        var upKind = downKind switch
        {
            FakeInputKind.KeyDown => FakeInputKind.KeyUp,
            FakeInputKind.MouseDown => FakeInputKind.MouseUp,
            _ => throw new ArgumentOutOfRangeException(nameof(downKind)),
        };

        var events = Events;
        int downs = events.Count(e => e.Kind == downKind);
        int ups = events.Count(e => e.Kind == upKind);
        return Math.Max(downs, ups);
    }

    public void Clear()
    {
        lock (_sync)
        {
            _events.Clear();
        }
    }

    public void KeyDown(int virtualKey, int scanCode) => Record(new FakeInput(FakeInputKind.KeyDown, virtualKey, scanCode));

    public void KeyUp(int virtualKey, int scanCode) => Record(new FakeInput(FakeInputKind.KeyUp, virtualKey, scanCode));

    public void MouseButtonDown(MouseButtonKind button) => Record(new FakeInput(FakeInputKind.MouseDown, (int)button));

    public void MouseButtonUp(MouseButtonKind button) => Record(new FakeInput(FakeInputKind.MouseUp, (int)button));

    public void MouseMoveAbsolute(int x, int y) => Record(new FakeInput(FakeInputKind.MouseMove, 0, 0, x, y));

    public void MouseWheel(int delta) => Record(new FakeInput(FakeInputKind.Wheel, 0, 0, 0, 0, delta));

    public CursorPoint GetCursorPosition()
    {
        lock (_sync)
        {
            _cursorReads++;
            return Cursor;
        }
    }

    private void Record(FakeInput input)
    {
        lock (_sync)
        {
            _events.Add(input);
        }

        var failure = Failure;
        var ex = failure?.Invoke(input);
        if (ex != null)
        {
            throw ex;
        }

        AfterInject?.Invoke(input);
    }
}
