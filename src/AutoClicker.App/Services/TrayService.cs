using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;

namespace AutoClicker.App.Services;

/// <summary>Tray icon, tooltip, and context menu built on Hardcodet.NotifyIcon.Wpf.</summary>
public sealed class TrayService : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly MenuItem _showItem;
    private readonly MenuItem _toggleItem;
    private readonly MenuItem _stopAllItem;
    private readonly MenuItem _exitItem;
    private bool _isActive;
    private bool _clickerActive;
    private bool _disposed;

    public TrayService()
    {
        _showItem = new MenuItem { Header = "Show Keyline" };
        _toggleItem = new MenuItem { Header = "Start Auto Clicker" };
        _stopAllItem = new MenuItem { Header = "Stop All", IsEnabled = false };
        _exitItem = new MenuItem { Header = "Exit" };

        _showItem.Click += (_, _) => ShowRequested?.Invoke();
        _toggleItem.Click += (_, _) => ToggleClickerRequested?.Invoke();
        _stopAllItem.Click += (_, _) => StopAllRequested?.Invoke();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        var menu = new ContextMenu();
        menu.Items.Add(_showItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(_toggleItem);
        menu.Items.Add(_stopAllItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(_exitItem);

        _icon = new TaskbarIcon
        {
            ToolTipText = "Keyline — Idle",
            ContextMenu = menu,
            Icon = LoadIcon(),
            Visibility = Visibility.Visible,
        };

        _icon.TrayMouseDoubleClick += (_, _) => ShowRequested?.Invoke();
        _icon.TrayContextMenuOpen += (_, _) => RefreshMenu();
    }

    public event Action? ShowRequested;

    public event Action? ToggleClickerRequested;

    public event Action? StopAllRequested;

    public event Action? ExitRequested;

    /// <summary>Updates the tray icon visibility, tooltip, and menu labels.</summary>
    public void Update(bool enabled, bool isActive, bool clickerActive, string tooltip)
    {
        if (_disposed)
        {
            return;
        }

        _isActive = isActive;
        _clickerActive = clickerActive;
        _icon.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

        if (enabled)
        {
            _icon.ToolTipText = tooltip.Length > 63 ? tooltip[..63] : tooltip;
            RefreshMenu();
        }
    }

    public void NotifyMinimized()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _icon.ShowBalloonTip(
                "Still running",
                "Keyline is still running in the notification area.",
                BalloonIcon.Info);
        }
        catch
        {
            // Balloons are a courtesy; ignore failures on systems where they are disabled.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _icon.Dispose();
        }
        catch
        {
            // Ignore disposal failures during shutdown.
        }
    }

    private void RefreshMenu()
    {
        _toggleItem.Header = _clickerActive ? "Stop Auto Clicker" : "Start Auto Clicker";
        _stopAllItem.IsEnabled = _isActive;
    }

    private static System.Drawing.Icon? LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute));
            if (resource?.Stream is { } stream)
            {
                using (stream)
                {
                    return new System.Drawing.Icon(stream, 32, 32);
                }
            }
        }
        catch
        {
            // Fall back to the executable icon below.
        }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                return System.Drawing.Icon.ExtractAssociatedIcon(exe);
            }
        }
        catch
        {
            // No icon available.
        }

        return null;
    }
}
