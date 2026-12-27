using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using Wpf.Ui.Controls;

namespace AutoClicker.App;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private readonly TrayService _tray;
    private bool _exiting;
    private bool _notifiedTrayMinimize;
    private bool _paletteNamesPending;

    public MainWindow(MainViewModel viewModel, TrayService tray)
    {
        _vm = viewModel;
        _tray = tray;
        DataContext = _vm;
        InitializeComponent();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.CommandPalette.PropertyChanged += OnCommandPalettePropertyChanged;
        _vm.CommandPalette.Items.CollectionChanged += OnPaletteItemsChanged;
        PaletteList.ItemContainerGenerator.StatusChanged += OnPaletteContainerStatusChanged;
    }

    /// <summary>Restores and focuses the window from the tray or a second launch.</summary>
    public void RestoreFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>Really exits, even when minimize-to-tray is enabled.</summary>
    public void ExitApplication()
    {
        _exiting = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ClampToMonitorWorkArea();
    }

    private void ClampToMonitorWorkArea()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            {
                return;
            }

            var dpiValue = 96u;
            try
            {
                dpiValue = GetDpiForWindow(hwnd);
            }
            catch
            {
                dpiValue = 0;
            }

            double scaleX;
            double scaleY;
            if (dpiValue > 0)
            {
                scaleX = dpiValue / 96.0;
                scaleY = scaleX;
            }
            else
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            }

            var workLeft = info.rcWork.Left / scaleX;
            var workTop = info.rcWork.Top / scaleY;
            var workWidth = (info.rcWork.Right - info.rcWork.Left) / scaleX;
            var workHeight = (info.rcWork.Bottom - info.rcWork.Top) / scaleY;

            var width = Math.Min(1120, Math.Max(MinWidth, workWidth));
            var height = Math.Min(740, Math.Max(MinHeight, workHeight));
            Width = width;
            Height = height;
            Left = workLeft + Math.Max(0, (workWidth - width) / 2);
            Top = workTop + Math.Max(0, (workHeight - height) / 2);
        }
        catch
        {
            // Keep the default placement if the monitor query fails.
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ClampToMonitorWorkArea();
        _vm.UpdateLayout(ActualWidth);
        _vm.MaybeShowStartupDialogs();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _vm.UpdateLayout(ActualWidth);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_exiting && _vm.Settings.UseTrayIcon && _vm.Settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            if (!_notifiedTrayMinimize)
            {
                _notifiedTrayMinimize = true;
                _tray.NotifyMinimized();
            }

            return;
        }

        try
        {
            _vm.SaveNow();
            _vm.SaveSettingsNow();
        }
        catch
        {
            // Shutdown continues even if saving fails; App.OnExit disposes the engine.
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.IsDialogOpen)
        {
            if (e.Key == Key.Escape && _vm.ShowDialogCancel)
            {
                _vm.DialogSecondaryCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (HotkeyCaptureScope.IsActive)
        {
            // A hotkey capture box owns the keyboard right now.
            return;
        }

        if (_vm.Macro is { IsCapturingActionKey: true } or { IsCapturingHoldKey: true } || _vm.Clicker.IsCapturingKey)
        {
            // Timeline / clicker / hold-key capture owns the keyboard right now.
            return;
        }

        var palette = _vm.CommandPalette;
        if (palette.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    palette.Close();
                    e.Handled = true;
                    return;
                case Key.Up:
                    palette.MoveSelection(-1);
                    e.Handled = true;
                    return;
                case Key.Down:
                    palette.MoveSelection(1);
                    e.Handled = true;
                    return;
                case Key.PageUp:
                    palette.MoveSelection(-8);
                    e.Handled = true;
                    return;
                case Key.PageDown:
                    palette.MoveSelection(8);
                    e.Handled = true;
                    return;
                case Key.Home:
                    palette.MoveToStart();
                    e.Handled = true;
                    return;
                case Key.End:
                    palette.MoveToEnd();
                    e.Handled = true;
                    return;
                case Key.Enter:
                    palette.ExecuteSelected();
                    e.Handled = true;
                    return;
                case Key.Tab:
                    // Keep keyboard focus inside the palette search box while it is open.
                    e.Handled = true;
                    if (!PaletteSearchBox.IsKeyboardFocusWithin)
                    {
                        PaletteSearchBox.Focus();
                    }

                    return;
            }

            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                palette.Close();
                e.Handled = true;
            }

            // Everything else belongs to the search box.
            return;
        }

        if (_vm.IsShortcutOverlayOpen)
        {
            if (e.Key == Key.Escape)
            {
                _vm.CloseShortcutOverlay();
                e.Handled = true;
            }
            else if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
            {
                _vm.CloseShortcutOverlay();
                e.Handled = true;
            }
            else if (e.Key == Key.OemQuestion && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                _vm.CloseShortcutOverlay();
                e.Handled = true;
            }

            // Swallow global shortcuts while the shortcut sheet is open; let Tab/Space/Enter reach the close button.
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.K && modifiers == ModifierKeys.Control)
        {
            _vm.OpenCommandPalette();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.P && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            _vm.OpenCommandPalette();
            e.Handled = true;
            return;
        }

        // Shortcut cheat-sheet: ? (Shift+/) or F1, but not while typing in a field.
        if (e.Key == Key.F1 && modifiers == ModifierKeys.None && !IsEditableFocus())
        {
            _vm.OpenShortcutOverlay();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.OemQuestion && modifiers == ModifierKeys.Shift && !IsEditableFocus())
        {
            _vm.OpenShortcutOverlay();
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.Control)
        {
            int? tab = e.Key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                _ => null,
            };

            if (tab is not null)
            {
                _vm.SelectedTab = tab.Value;
                e.Handled = true;
            }
        }
    }

    private void ProfileMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileMenuButton.ContextMenu is not { } menu)
        {
            return;
        }

        menu.PlacementTarget = ProfileMenuButton;
        menu.Placement = PlacementMode.Bottom;
        menu.DataContext = _vm;
        menu.IsOpen = true;
    }

    private void DialogScrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm.ShowDialogCancel)
        {
            _vm.DialogSecondaryCommand.Execute(null);
        }
    }

    private void ShortcutScrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CloseShortcutOverlay();
    }

    /// <summary>True when keyboard focus is inside a text input or combo box (shortcut keys should type, not open overlays).</summary>
    private static bool IsEditableFocus()
    {
        var current = Keyboard.FocusedElement as DependencyObject;
        var guard = 0;
        while (current is not null && guard++ < 128)
        {
            if (current is TextBoxBase or ComboBoxItem || (current is ComboBox combo && combo.IsEditable))
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Command palette interactions
    // ------------------------------------------------------------------

    private void PaletteScrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CommandPalette.Close();
    }

    private void PaletteItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is ListBoxItem item && !item.IsSelected)
        {
            item.IsSelected = true;
        }
    }

    private void PaletteItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: PaletteCommand command })
        {
            e.Handled = true;
            _vm.CommandPalette.ExecuteItem(command);
        }
    }

    private void OnCommandPalettePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CommandPaletteViewModel.IsOpen) && _vm.CommandPalette.IsOpen)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_vm.CommandPalette.IsOpen)
                {
                    return;
                }

                PaletteSearchBox.Focus();
                PaletteSearchBox.SelectAll();
                ScrollPaletteSelectionIntoView();
                SchedulePaletteAutomationNames();
            }), DispatcherPriority.Input);
        }
        else if (e.PropertyName == nameof(CommandPaletteViewModel.SelectedItem) && _vm.CommandPalette.IsOpen)
        {
            Dispatcher.BeginInvoke(new Action(ScrollPaletteSelectionIntoView), DispatcherPriority.Loaded);
        }
    }

    private void ScrollPaletteSelectionIntoView()
    {
        if (PaletteList.SelectedItem is { } selected)
        {
            PaletteList.ScrollIntoView(selected);
        }
    }

    // ------------------------------------------------------------------
    // Command palette accessibility: readable item names for UIA
    // ------------------------------------------------------------------

    private void OnPaletteItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        SchedulePaletteAutomationNames();

    private void OnPaletteContainerStatusChanged(object? sender, EventArgs e)
    {
        if (PaletteList.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated)
        {
            SchedulePaletteAutomationNames();
        }
    }

    private void SchedulePaletteAutomationNames()
    {
        if (_paletteNamesPending)
        {
            return;
        }

        _paletteNamesPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _paletteNamesPending = false;
            ApplyPaletteItemAutomationNames();
        }), DispatcherPriority.Loaded);
    }

    private void ApplyPaletteItemAutomationNames()
    {
        var count = PaletteList.Items.Count;
        for (var i = 0; i < count; i++)
        {
            if (PaletteList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
            {
                continue;
            }

            var name = PaletteList.Items[i] switch
            {
                PaletteCommand command => command.Title,
                null => string.Empty,
                var other => other.ToString() ?? string.Empty,
            };

            if (!string.IsNullOrEmpty(name))
            {
                AutomationProperties.SetName(container, name);
            }
        }
    }

    // ------------------------------------------------------------------
    // Toasts / dialogs
    // ------------------------------------------------------------------

    private void Toast_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border border || !SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        border.Opacity = 0;
        var translate = new TranslateTransform(0, 8);
        border.RenderTransform = translate;
        var duration = new Duration(TimeSpan.FromMilliseconds(150));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        border.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsShortcutOverlayOpen) && _vm.IsShortcutOverlayOpen)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_vm.IsShortcutOverlayOpen)
                {
                    ShortcutCloseButton.Focus();
                }
            }), DispatcherPriority.Input);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsDialogOpen) && _vm.IsDialogOpen)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_vm.IsDialogOpen)
                {
                    return;
                }

                if (_vm.DialogHasInput)
                {
                    DialogInputBox.Focus();
                    DialogInputBox.SelectAll();
                }
                else
                {
                    DialogPrimaryButton.Focus();
                }
            }), DispatcherPriority.Input);
        }
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
