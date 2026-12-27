using System.Collections.ObjectModel;
using System.Globalization;
using AutoClicker.Core.Models;
using Wpf.Ui.Controls;

namespace AutoClicker.App.ViewModels;

/// <summary>One line in the Workbench OUTPUT log.</summary>
public sealed class LogEntryViewModel
{
    public LogEntryViewModel(string kind, string tag, string message, DateTime timestamp)
    {
        Kind = kind;
        Tag = tag.PadRight(6);
        Message = message;
        TimeText = timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    /// <summary>ready, start, done, stop, error, record, warn, info (drives the tag colour).</summary>
    public string Kind { get; }

    public string Tag { get; }

    public string Message { get; }

    public string TimeText { get; }
}

/// <summary>Display wrapper for a finished run in RECENT RUNS.</summary>
public sealed class RunHistoryEntryViewModel
{
    public RunHistoryEntryViewModel(RunHistoryEntry entry)
    {
        Entry = entry;
        OutcomeKind = entry.Outcome is "Completed" or "Stopped" or "Error" ? entry.Outcome : "Stopped";
        TitleText = string.IsNullOrWhiteSpace(entry.TargetName) ? entry.Mode : $"{entry.Mode} · {entry.TargetName}";
    }

    public RunHistoryEntry Entry { get; }

    public string OutcomeKind { get; }

    public string OutcomeText => OutcomeKind;

    public string TitleText { get; }

    public string MetaLine
    {
        get
        {
            var parts = new List<string>(5);
            if (!string.IsNullOrWhiteSpace(Entry.ProfileName))
            {
                parts.Add(Entry.ProfileName);
            }

            if (Entry.Mode == "Auto Clicker" || Entry.ClickCount > 0)
            {
                parts.Add($"{Entry.ClickCount:N0} clicks");
            }

            parts.Add(MacroFormatting.FormatDuration(Entry.DurationMs));

            if (Entry.AverageCps > 0 || Entry.PeakCps > 0)
            {
                parts.Add($"avg {Entry.AverageCps:0.0} · peak {Entry.PeakCps:0.0} cps");
            }

            parts.Add(Entry.StartedAt.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture));
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>A contiguous run of title characters; highlighted when it matched the fuzzy query.</summary>
public sealed class PaletteTitleSpan
{
    public PaletteTitleSpan(string text, bool isMatch)
    {
        Text = text;
        IsMatch = isMatch;
    }

    public string Text { get; }

    public bool IsMatch { get; }

    /// <summary>Builds contiguous spans for a title, marking the given character indices as matches.</summary>
    public static IReadOnlyList<PaletteTitleSpan> Build(string title, IReadOnlyCollection<int>? matchedIndices)
    {
        if (string.IsNullOrEmpty(title))
        {
            return Array.Empty<PaletteTitleSpan>();
        }

        if (matchedIndices is null || matchedIndices.Count == 0)
        {
            return new[] { new PaletteTitleSpan(title, false) };
        }

        var matched = new HashSet<int>();
        foreach (var index in matchedIndices)
        {
            if (index >= 0 && index < title.Length)
            {
                matched.Add(index);
            }
        }

        if (matched.Count == 0)
        {
            return new[] { new PaletteTitleSpan(title, false) };
        }

        var spans = new List<PaletteTitleSpan>();
        var start = 0;
        var currentMatch = matched.Contains(0);
        for (var i = 1; i <= title.Length; i++)
        {
            var nextMatch = i < title.Length && matched.Contains(i);
            if (i == title.Length || nextMatch != currentMatch)
            {
                spans.Add(new PaletteTitleSpan(title[start..i], currentMatch));
                start = i;
                currentMatch = nextMatch;
            }
        }

        return spans;
    }
}

/// <summary>One executable entry in the command palette.</summary>
public sealed class PaletteCommand : ObservableObject
{
    private string _groupDisplay;
    private IReadOnlyList<PaletteTitleSpan> _titleSpans;
    private bool _isRecent;

    public PaletteCommand(
        string title,
        string group,
        string keywords,
        SymbolRegular glyph,
        Action execute,
        string? shortcut = null,
        string? id = null)
    {
        Title = title ?? string.Empty;
        Group = group ?? string.Empty;
        Keywords = keywords ?? string.Empty;
        Glyph = glyph;
        Execute = execute ?? throw new ArgumentNullException(nameof(execute));
        Shortcut = shortcut;
        Id = string.IsNullOrWhiteSpace(id) ? $"{Group}:{Title}" : id!;
        _groupDisplay = Group.ToUpperInvariant();
        _titleSpans = PaletteTitleSpan.Build(Title, null);
        SearchText = $"{Title} {Group} {Keywords}".ToLowerInvariant();
    }

    /// <summary>Stable identity used for session recents (survives title/state changes between opens).</summary>
    public string Id { get; }

    public string Title { get; }

    public string Group { get; }

    /// <summary>Group label shown at the right of the row; "RECENT" for recently executed commands on an empty query.</summary>
    public string GroupDisplay
    {
        get => _groupDisplay;
        private set => Set(ref _groupDisplay, value);
    }

    public string Keywords { get; }

    public string SearchText { get; }

    public SymbolRegular Glyph { get; }

    public Action Execute { get; }

    public string? Shortcut { get; }

    public bool HasShortcut => !string.IsNullOrEmpty(Shortcut);

    /// <summary>Title split into spans so fuzzy-matched characters can be emphasized.</summary>
    public IReadOnlyList<PaletteTitleSpan> TitleSpans
    {
        get => _titleSpans;
        private set => Set(ref _titleSpans, value);
    }

    public bool IsRecent
    {
        get => _isRecent;
        private set => Set(ref _isRecent, value);
    }

    public void ResetPresentation()
    {
        IsRecent = false;
        SetGroupDisplay(Group.ToUpperInvariant());
        SetTitleHighlight(null);
    }

    public void MarkRecent()
    {
        IsRecent = true;
        SetGroupDisplay("RECENT");
    }

    public void SetGroupDisplay(string display)
    {
        if (!string.Equals(_groupDisplay, display, StringComparison.Ordinal))
        {
            GroupDisplay = display;
        }
    }

    public void SetTitleHighlight(IReadOnlyCollection<int>? matchedIndices)
    {
        var spans = PaletteTitleSpan.Build(Title, matchedIndices);
        if (spans.Count == _titleSpans.Count)
        {
            var same = true;
            for (var i = 0; i < spans.Count; i++)
            {
                if (!string.Equals(spans[i].Text, _titleSpans[i].Text, StringComparison.Ordinal)
                    || spans[i].IsMatch != _titleSpans[i].IsMatch)
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return;
            }
        }

        TitleSpans = spans;
    }
}

/// <summary>Scored fuzzy subsequence matcher for palette commands (title first, then group, then keywords).</summary>
internal static class PaletteFuzzyMatcher
{
    private const double PerCharScore = 4.0;
    private const double WordBoundaryBonus = 6.0;
    private const double ConsecutiveBonus = 5.0;
    private const double GapPenalty = 0.15;
    private const double TitleWeight = 1.0;
    private const double GroupWeight = 0.55;
    private const double KeywordsWeight = 0.45;
    private const double TitleFieldBonus = 10.0;
    private const double GroupFieldBonus = 3.0;
    private const double KeywordsFieldBonus = 1.5;
    private const double Epsilon = 1e-9;

    /// <summary>
    /// Every token must match as a case-insensitive subsequence. A token prefers the title, then the group,
    /// then the keywords. Title indices are collected for highlighting.
    /// </summary>
    public static bool TryMatchCommand(PaletteCommand command, string[] lowerTokens, HashSet<int> titleIndices, out double score)
    {
        score = 0;
        if (lowerTokens.Length == 0)
        {
            return true;
        }

        foreach (var token in lowerTokens)
        {
            if (TryMatchField(command.Title, token, out var titleScore, out var titleMatched))
            {
                score += titleScore * TitleWeight + TitleFieldBonus;
                foreach (var index in titleMatched)
                {
                    titleIndices.Add(index);
                }

                continue;
            }

            if (TryMatchField(command.Group, token, out var groupScore, out _))
            {
                score += groupScore * GroupWeight + GroupFieldBonus;
                continue;
            }

            if (TryMatchField(command.Keywords, token, out var keywordScore, out _))
            {
                score += keywordScore * KeywordsWeight + KeywordsFieldBonus;
                continue;
            }

            score = 0;
            return false;
        }

        return true;
    }

    /// <summary>Best-scoring subsequence match of <paramref name="lowerToken"/> inside <paramref name="text"/>.</summary>
    public static bool TryMatchField(string text, string lowerToken, out double score, out int[] indices)
    {
        score = 0;
        indices = Array.Empty<int>();
        if (string.IsNullOrEmpty(lowerToken))
        {
            return true;
        }

        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var n = text.Length;
        var m = lowerToken.Length;
        if (m > n)
        {
            return false;
        }

        var best = new double[m + 1, n];
        var previous = new int[m + 1, n];
        for (var j = 0; j <= m; j++)
        {
            for (var i = 0; i < n; i++)
            {
                best[j, i] = double.NegativeInfinity;
                previous[j, i] = -1;
            }
        }

        for (var i = 0; i < n; i++)
        {
            if (char.ToLowerInvariant(text[i]) == lowerToken[0])
            {
                best[1, i] = CharScore(text, i);
            }
        }

        for (var j = 2; j <= m; j++)
        {
            for (var i = 0; i < n; i++)
            {
                if (char.ToLowerInvariant(text[i]) != lowerToken[j - 1])
                {
                    continue;
                }

                var charScore = CharScore(text, i);
                var bestPrev = double.NegativeInfinity;
                var bestPrevIndex = -1;
                for (var p = 0; p < i; p++)
                {
                    if (double.IsNegativeInfinity(best[j - 1, p]))
                    {
                        continue;
                    }

                    var gap = i - p - 1;
                    var candidate = best[j - 1, p] + charScore
                        + (gap == 0 ? ConsecutiveBonus : -gap * GapPenalty);
                    if (candidate > bestPrev + Epsilon)
                    {
                        bestPrev = candidate;
                        bestPrevIndex = p;
                    }
                }

                best[j, i] = bestPrev;
                previous[j, i] = bestPrevIndex;
            }
        }

        var finalScore = double.NegativeInfinity;
        var endIndex = -1;
        for (var i = 0; i < n; i++)
        {
            if (best[m, i] > finalScore + Epsilon)
            {
                finalScore = best[m, i];
                endIndex = i;
            }
        }

        if (endIndex < 0 || double.IsNegativeInfinity(finalScore))
        {
            return false;
        }

        var result = new int[m];
        var cursor = endIndex;
        for (var j = m; j >= 1; j--)
        {
            result[j - 1] = cursor;
            cursor = previous[j, cursor];
        }

        indices = result;
        score = finalScore;
        return true;
    }

    private static double CharScore(string text, int index)
    {
        var score = PerCharScore;
        if (IsWordBoundary(text, index))
        {
            score += WordBoundaryBonus;
        }

        return score;
    }

    private static bool IsWordBoundary(string text, int index)
    {
        if (index <= 0)
        {
            return true;
        }

        var previous = text[index - 1];
        if (!char.IsLetterOrDigit(previous))
        {
            return true;
        }

        // camelCase boundary
        return char.IsUpper(text[index]) && char.IsLower(previous);
    }
}

/// <summary>State for the Ctrl+K command palette overlay (fuzzy filtering, recents, selection, execution).</summary>
public sealed class CommandPaletteViewModel : ObservableObject
{
    public const int MaxRecentCommands = 6;

    private readonly List<PaletteCommand> _all = new();
    private readonly List<string> _recentIds = new();
    private string _query = string.Empty;
    private PaletteCommand? _selectedItem;
    private bool _isOpen;

    public ObservableCollection<PaletteCommand> Items { get; } = new();

    /// <summary>Session-only ids of the most recently executed commands (newest first, max 6).</summary>
    public IReadOnlyList<string> RecentCommandIds => _recentIds;

    public int RecentCount => _recentIds.Count;

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public string Query
    {
        get => _query;
        set
        {
            var next = value ?? string.Empty;
            if (Set(ref _query, next))
            {
                OnPropertyChanged(nameof(HasQuery));
                OnPropertyChanged(nameof(EmptyText));
                ApplyFilter();
            }
        }
    }

    public bool HasQuery => _query.Length > 0;

    public PaletteCommand? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (Set(ref _selectedItem, value))
            {
                OnPropertyChanged(nameof(SelectedIndex));
            }
        }
    }

    public int SelectedIndex => _selectedItem is null ? -1 : Items.IndexOf(_selectedItem);

    public bool HasItems => Items.Count > 0;

    public bool HasNoItems => Items.Count == 0;

    public string EmptyText => $"No commands match \u201C{_query.Trim()}\u201D.";

    public void Open(IEnumerable<PaletteCommand> commands)
    {
        _all.Clear();
        if (commands is not null)
        {
            _all.AddRange(commands);
        }

        // Drop recents whose command no longer exists in the rebuilt list (e.g. a deleted macro).
        var available = new HashSet<string>(_all.Select(c => c.Id), StringComparer.Ordinal);
        _recentIds.RemoveAll(id => !available.Contains(id));

        if (_query.Length > 0)
        {
            _query = string.Empty;
            OnPropertyChanged(nameof(Query));
            OnPropertyChanged(nameof(HasQuery));
            OnPropertyChanged(nameof(EmptyText));
        }

        ApplyFilter();
        IsOpen = true;
    }

    public void Close()
    {
        IsOpen = false;
    }

    public void MoveSelection(int delta)
    {
        if (Items.Count == 0)
        {
            SelectedItem = null;
            return;
        }

        var current = SelectedIndex;
        var next = current < 0 ? 0 : ((current + delta) % Items.Count + Items.Count) % Items.Count;
        SelectedItem = Items[next];
    }

    public void MoveToStart()
    {
        if (Items.Count > 0)
        {
            SelectedItem = Items[0];
        }
    }

    public void MoveToEnd()
    {
        if (Items.Count > 0)
        {
            SelectedItem = Items[^1];
        }
    }

    public void SelectIndex(int index)
    {
        if (index >= 0 && index < Items.Count)
        {
            SelectedItem = Items[index];
        }
    }

    public void ExecuteSelected()
    {
        if (SelectedItem is { } command)
        {
            ExecuteItem(command);
        }
    }

    public void ExecuteItem(PaletteCommand command)
    {
        if (command is null)
        {
            return;
        }

        RecordRecent(command.Id);
        Close();
        command.Execute();
    }

    private void RecordRecent(string id)
    {
        _recentIds.Remove(id);
        _recentIds.Insert(0, id);
        while (_recentIds.Count > MaxRecentCommands)
        {
            _recentIds.RemoveAt(_recentIds.Count - 1);
        }
    }

    private void ApplyFilter()
    {
        var tokens = _query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var command in _all)
        {
            command.ResetPresentation();
        }

        if (tokens.Length == 0)
        {
            // Empty query: recent commands first under "RECENT", then the rest in their natural order.
            var recentCommands = new List<PaletteCommand>();
            var recentIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in _recentIds)
            {
                var match = _all.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));
                if (match is not null && recentIds.Add(match.Id))
                {
                    match.MarkRecent();
                    recentCommands.Add(match);
                }
            }

            var ordered = new List<PaletteCommand>(_all.Count);
            ordered.AddRange(recentCommands);
            foreach (var command in _all)
            {
                if (!recentIds.Contains(command.Id))
                {
                    ordered.Add(command);
                }
            }

            ReplaceItems(ordered);
            return;
        }

        var lowerTokens = tokens.Select(t => t.ToLowerInvariant()).ToArray();
        var scored = new List<(PaletteCommand Command, double Score, int Index, int[] TitleIndices)>();
        for (var index = 0; index < _all.Count; index++)
        {
            var command = _all[index];
            var titleIndices = new HashSet<int>();
            if (!PaletteFuzzyMatcher.TryMatchCommand(command, lowerTokens, titleIndices, out var score))
            {
                continue;
            }

            var recentIndex = _recentIds.IndexOf(command.Id);
            if (recentIndex >= 0)
            {
                score += (MaxRecentCommands - recentIndex) * 0.25;
            }

            scored.Add((command, score, index, titleIndices.OrderBy(i => i).ToArray()));
        }

        var orderedScored = scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Index)
            .ToList();

        foreach (var entry in orderedScored)
        {
            entry.Command.SetTitleHighlight(entry.TitleIndices);
        }

        ReplaceItems(orderedScored.Select(s => s.Command));
    }

    private void ReplaceItems(IEnumerable<PaletteCommand> commands)
    {
        Items.Clear();
        foreach (var command in commands)
        {
            Items.Add(command);
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        OnPropertyChanged(nameof(EmptyText));
        SelectedItem = Items.FirstOrDefault();
    }
}
