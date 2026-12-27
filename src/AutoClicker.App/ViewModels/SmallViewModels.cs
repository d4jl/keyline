using System.Collections.ObjectModel;
using AutoClicker.App.Services;
using AutoClicker.Core.Models;

namespace AutoClicker.App.ViewModels;

public enum LayoutMode
{
    Compact,
    Medium,
    Wide,
}

/// <summary>Tracks the responsive breakpoint from the window width.</summary>
public sealed class LayoutViewModel : ObservableObject
{
    public const double MediumBreakpoint = 900;
    public const double WideBreakpoint = 1200;

    private LayoutMode _mode = LayoutMode.Wide;

    public LayoutMode Mode
    {
        get => _mode;
        private set
        {
            if (Set(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsCompact));
                OnPropertyChanged(nameof(IsMedium));
                OnPropertyChanged(nameof(IsWide));
                OnPropertyChanged(nameof(IsCompactOrMedium));
                OnPropertyChanged(nameof(IsWideOrMedium));
            }
        }
    }

    public bool IsCompact => Mode == LayoutMode.Compact;

    public bool IsMedium => Mode == LayoutMode.Medium;

    public bool IsWide => Mode == LayoutMode.Wide;

    public bool IsCompactOrMedium => Mode != LayoutMode.Wide;

    public bool IsWideOrMedium => Mode != LayoutMode.Compact;

    public void Update(double width)
    {
        if (double.IsNaN(width) || width <= 0)
        {
            return;
        }

        Mode = width >= WideBreakpoint
            ? LayoutMode.Wide
            : width >= MediumBreakpoint
                ? LayoutMode.Medium
                : LayoutMode.Compact;
    }
}

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed class ToastViewModel : ObservableObject
{
    public ToastViewModel(string message, ToastKind kind)
    {
        Message = message;
        Kind = kind;
    }

    public string Message { get; }

    public ToastKind Kind { get; }

    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
}

/// <summary>One global hotkey row (Settings or Macro trigger) with capture + validation feedback.</summary>
public sealed class HotkeySlotViewModel : ObservableObject
{
    private readonly Func<HotkeyBinding?> _getter;
    private readonly Func<HotkeyBinding?, string?> _setter;
    private string _description;
    private string? _error;

    public HotkeySlotViewModel(
        string title,
        string description,
        bool allowClear,
        Func<HotkeyBinding?> getter,
        Func<HotkeyBinding?, string?> setter)
    {
        Title = title;
        _description = description;
        AllowClear = allowClear;
        _getter = getter;
        _setter = setter;
    }

    public string Title { get; }

    public string Description
    {
        get => _description;
        private set
        {
            if (Set(ref _description, value))
            {
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Updates the helper text (for example when a macro switches between Tap and Hold to run).</summary>
    public void SetDescription(string description) => Description = description;

    public bool AllowClear { get; }

    public HotkeyBinding? Binding => _getter();

    public bool IsBound => _getter() is not null;

    public string DisplayText => HotkeyDisplay.Format(_getter());

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_error);

    public bool TryApply(HotkeyBinding? candidate)
    {
        var error = _setter(candidate);
        Error = error;
        Refresh();
        return error is null;
    }

    public void ClearError() => Error = null;

    public void SetError(string? error) => Error = error;

    public void Refresh()
    {
        OnPropertyChanged(nameof(Binding));
        OnPropertyChanged(nameof(IsBound));
        OnPropertyChanged(nameof(DisplayText));
    }
}

public enum DialogToneKind
{
    Default,
    Warning,
    Danger,
}
