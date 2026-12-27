using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App;

/// <summary>
/// Optional always-on-top mini controller (300x112 DIP expanded / 240x72 DIP compact surface).
/// Binds to the shared MainViewModel, follows the active theme through DynamicResource tokens,
/// remembers its position (with virtual-screen edge snapping and compact/expanded mode) in AppSettings,
/// and never starts automation.
/// </summary>
public partial class MiniHudWindow : Window
{
    // Window sizes include the 8px transparent shadow margin around the surface Border.
    internal const double ExpandedWidth = 316;
    internal const double ExpandedHeight = 128;
    internal const double CompactWidth = 256;
    internal const double CompactHeight = 88;
    private const double ExpandedGraphExtra = 38;
    private const double CompactGraphExtra = 28;

    private bool _allowClose;
    private bool _placed;
    private bool _compact;
    private MainViewModel? _observedVm;

    public MiniHudWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ObserveViewModel(DataContext as MainViewModel);
            if (!_placed)
            {
                PreparePlacement();
            }
        };
        Unloaded += (_, _) => ObserveViewModel(null);
    }

    private void ObserveViewModel(MainViewModel? vm)
    {
        if (ReferenceEquals(_observedVm, vm))
        {
            return;
        }

        if (_observedVm is not null)
        {
            _observedVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _observedVm = vm;
        if (_observedVm is not null)
        {
            _observedVm.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.HudShowGraph) or null or "")
        {
            ApplyLayout(_compact);
        }
    }

    /// <summary>True while the compact layout is active.</summary>
    public bool IsCompact => _compact;

    /// <summary>
    /// Applies the saved compact/expanded layout and restores the remembered position (or the default
    /// top-right of the primary work area), clamped fully into the current virtual screen. Safe to call
    /// before <see cref="Window.Show"/> so the HUD appears at its final size and place without flicker.
    /// </summary>
    public void PreparePlacement()
    {
        _placed = true;
        try
        {
            var settings = (DataContext as MainViewModel)?.Settings;
            ApplyLayout(settings?.MiniHudCompact ?? false);

            var virtualScreen = GetVirtualScreenRect();
            var workArea = GetPrimaryWorkAreaRect(virtualScreen);
            var position = HudPlacement.ResolveInitialPosition(
                settings?.MiniHudLeft,
                settings?.MiniHudTop,
                Width,
                Height,
                virtualScreen,
                workArea);

            Left = position.Left;
            Top = position.Top;
        }
        catch
        {
            // Keep whatever placement the window already has if screen metrics or settings can't be read.
        }
    }

    /// <summary>Allows the window to close for real during application exit.</summary>
    public void CloseForExit()
    {
        _allowClose = true;
        try
        {
            Close();
        }
        catch
        {
            // Ignore failures during shutdown.
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        // Hiding is always handled by App through ShowMiniHud; never let an accidental close create a zombie window.
        e.Cancel = true;
        Hide();
    }

    private void CollapseHud_Click(object sender, RoutedEventArgs e) => SetCompactMode(true);

    private void ExpandHud_Click(object sender, RoutedEventArgs e) => SetCompactMode(false);

    /// <summary>
    /// Switches between expanded and compact layouts, keeping the HUD anchored to any nearby/snapped screen edge,
    /// persists <see cref="AutoClicker.Core.Models.AppSettings.MiniHudCompact"/> and the resulting position.
    /// </summary>
    private void SetCompactMode(bool compact)
    {
        if (_compact == compact)
        {
            return;
        }

        var oldLeft = Left;
        var oldTop = Top;
        var oldWidth = Width;
        var oldHeight = Height;

        ApplyLayout(compact);

        try
        {
            if (double.IsFinite(oldLeft) && double.IsFinite(oldTop))
            {
                var position = HudPlacement.RepositionForResize(
                    oldLeft,
                    oldTop,
                    oldWidth,
                    oldHeight,
                    Width,
                    Height,
                    GetVirtualScreenRect());
                Left = position.Left;
                Top = position.Top;
            }
            else
            {
                // The HUD was not placed yet (no usable Left/Top): start from the default top-right corner.
                var virtualScreen = GetVirtualScreenRect();
                var position = HudPlacement.ResolveInitialPosition(null, null, Width, Height, virtualScreen, GetPrimaryWorkAreaRect(virtualScreen));
                Left = position.Left;
                Top = position.Top;
            }
        }
        catch
        {
            // If screen metrics can't be read, keep the current top-left.
        }

        if (DataContext is MainViewModel vm)
        {
            vm.Settings.MiniHudCompact = compact;
        }

        PersistPlacement();
    }

    private void ApplyLayout(bool compact)
    {
        _compact = compact;
        ExpandedContent.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactContent.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        var showGraph = (DataContext as MainViewModel)?.HudShowGraph == true;
        Width = compact ? CompactWidth : ExpandedWidth;
        Height = (compact ? CompactHeight : ExpandedHeight) + (showGraph ? (compact ? CompactGraphExtra : ExpandedGraphExtra) : 0);
    }

    private void Hud_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            if (DataContext is MainViewModel vm)
            {
                vm.ShowMainWindowCommand.Execute(null);
            }

            return;
        }

        var leftBefore = Left;
        var topBefore = Top;

        try
        {
            DragMove();
        }
        catch
        {
            // DragMove throws if the mouse was released before the drag started.
        }

        // A plain click (no movement) should not re-snap or rewrite settings; only an actual drag does.
        if (Left != leftBefore || Top != topBefore)
        {
            SnapAfterDrag();
        }
    }

    /// <summary>Snaps the dropped HUD to nearby virtual-screen edges, clamps it on-screen and saves the result.</summary>
    private void SnapAfterDrag()
    {
        try
        {
            if (!double.IsFinite(Left) || !double.IsFinite(Top))
            {
                return;
            }

            var position = HudPlacement.SnapAndClamp(Left, Top, Width, Height, GetVirtualScreenRect());
            Left = position.Left;
            Top = position.Top;
        }
        catch
        {
            // Keep the dropped position if screen metrics can't be read.
        }

        PersistPlacement();
    }

    /// <summary>Stores the final Left/Top (DIPs) in AppSettings and writes settings to disk immediately.</summary>
    private void PersistPlacement()
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        try
        {
            if (double.IsFinite(Left) && double.IsFinite(Top))
            {
                vm.Settings.MiniHudLeft = Left;
                vm.Settings.MiniHudTop = Top;
            }

            vm.SaveSettingsNow();
        }
        catch
        {
            // Position persistence is best-effort and must never break the HUD.
        }
    }

    private static HudScreenRect GetVirtualScreenRect()
    {
        try
        {
            var width = SystemParameters.VirtualScreenWidth;
            var height = SystemParameters.VirtualScreenHeight;
            if (width > 0 && height > 0)
            {
                return new HudScreenRect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, width, height);
            }
        }
        catch
        {
            // Fall back to the primary work area below.
        }

        return GetPrimaryWorkAreaRect(new HudScreenRect(0, 0, 0, 0));
    }

    private static HudScreenRect GetPrimaryWorkAreaRect(HudScreenRect fallback)
    {
        try
        {
            var area = SystemParameters.WorkArea;
            if (area.Width > 0 && area.Height > 0)
            {
                return new HudScreenRect(area.Left, area.Top, area.Width, area.Height);
            }
        }
        catch
        {
            // Use fallback bounds.
        }

        return fallback;
    }
}
