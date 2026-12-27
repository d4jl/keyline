using AutoClicker.Core.Models;

namespace AutoClicker.App.ViewModels;

/// <summary>
/// Immutable "before" snapshot of a macro for the timeline Undo/Redo stack: a deep clone of the definition
/// plus the zero-based index of the primary selected action (or null when nothing was selected).
/// </summary>
public sealed class MacroEditSnapshot
{
    public MacroEditSnapshot(MacroDefinition macro, int? selectedActionIndex)
    {
        Macro = macro;
        SelectedActionIndex = selectedActionIndex;
    }

    public MacroDefinition Macro { get; }

    public int? SelectedActionIndex { get; }
}

/// <summary>
/// Snapshot-based Undo/Redo history for a single selected macro. Keeps at most <see cref="DefaultCapacity"/>
/// entries in each direction. Consecutive edits that share a coalesce key (for example typing in the same
/// text field) collapse into the first snapshot of the burst until <see cref="EndCoalescing"/> is called.
/// </summary>
public sealed class MacroEditHistory
{
    public const int DefaultCapacity = 100;

    private readonly List<Entry> _undo = new();
    private readonly List<Entry> _redo = new();
    private readonly int _capacity;
    private string? _lastCoalesceKey;

    public MacroEditHistory(int capacity = DefaultCapacity)
    {
        _capacity = Math.Max(1, capacity);
    }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public int UndoDepth => _undo.Count;

    public int RedoDepth => _redo.Count;

    /// <summary>
    /// Records a "before" snapshot. Returns false when the push was folded into the previous coalesced edit.
    /// A new snapshot always clears the redo branch.
    /// </summary>
    public bool Push(MacroEditSnapshot before, string? coalesceKey = null)
    {
        if (coalesceKey is not null && string.Equals(_lastCoalesceKey, coalesceKey, StringComparison.Ordinal))
        {
            // Same editing burst (e.g. one keystroke in a text field): the first snapshot of the burst stays on top.
            return false;
        }

        _undo.Add(new Entry(before, coalesceKey));
        while (_undo.Count > _capacity)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
        _lastCoalesceKey = coalesceKey;
        return true;
    }

    /// <summary>Ends the current coalescing burst so the next edit pushes a fresh snapshot.</summary>
    public void EndCoalescing() => _lastCoalesceKey = null;

    /// <summary>Pops the previous state and pushes <paramref name="current"/> onto the redo stack.</summary>
    public MacroEditSnapshot? Undo(MacroEditSnapshot current)
    {
        _lastCoalesceKey = null;
        if (_undo.Count == 0)
        {
            return null;
        }

        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(new Entry(current, null));
        while (_redo.Count > _capacity)
        {
            _redo.RemoveAt(0);
        }

        return entry.Snapshot;
    }

    /// <summary>Pops the next redo state and pushes <paramref name="current"/> back onto the undo stack.</summary>
    public MacroEditSnapshot? Redo(MacroEditSnapshot current)
    {
        _lastCoalesceKey = null;
        if (_redo.Count == 0)
        {
            return null;
        }

        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(new Entry(current, null));
        while (_undo.Count > _capacity)
        {
            _undo.RemoveAt(0);
        }

        return entry.Snapshot;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _lastCoalesceKey = null;
    }

    private readonly record struct Entry(MacroEditSnapshot Snapshot, string? CoalesceKey);
}
