using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AutoClicker.Core.Models;

namespace AutoClicker.App.Services;

/// <summary>
/// Full-virtual-screen overlay picker: the user clicks anywhere on any monitor and receives the
/// physical virtual-desktop pixel coordinate (Esc or right-click cancels).
/// </summary>
public static class ScreenPointPicker
{
    public static Task<CursorPoint?> PickAsync()
    {
        var window = new ScreenPointPickerWindow();
        return window.PickAsync();
    }
}

internal sealed class ScreenPointPickerWindow : Window
{
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const uint SwpShowWindow = 0x0040;

    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly Brush OverlayBrush = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0));
    private static readonly Brush HintBackground = new SolidColorBrush(Color.FromArgb(0xEE, 13, 17, 23));
    private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(34, 211, 238));
    private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(230, 237, 243));
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(150, 165, 185));

    private readonly TaskCompletionSource<CursorPoint?> _result = new();
    private readonly TextBlock _coordinateText;
    private bool _completed;

    public ScreenPointPickerWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = OverlayBrush;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.Cross;
        Focusable = true;
        Left = 0;
        Top = 0;
        Width = 100;
        Height = 100;

        var root = new Grid();
        root.Children.Add(new Border
        {
            BorderBrush = AccentBrush,
            BorderThickness = new Thickness(2),
            IsHitTestVisible = false,
        });

        _coordinateText = new TextBlock
        {
            Text = "X: —   Y: —",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
            FontFamily = new FontFamily("Consolas"),
        };

        var hint = new StackPanel
        {
            Margin = new Thickness(16, 12, 16, 12),
        };
        hint.Children.Add(new TextBlock
        {
            Text = "Select point",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        hint.Children.Add(_coordinateText);
        hint.Children.Add(new TextBlock
        {
            Text = "Click to capture · Esc or right-click to cancel",
            FontSize = 11,
            Foreground = MutedBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        });

        var hintCard = new Border
        {
            Background = HintBackground,
            BorderBrush = AccentBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = hint,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 56),
            IsHitTestVisible = false,
        };
        root.Children.Add(hintCard);
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Complete(null);
            }
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Complete(ReadCursor());
        };
        PreviewMouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            Complete(null);
        };
        MouseMove += (_, _) =>
        {
            var point = ReadCursor();
            if (point is not null)
            {
                _coordinateText.Text = $"X: {point.Value.X}   Y: {point.Value.Y}";
            }
        };
        Closed += (_, _) => Complete(null);
    }

    public Task<CursorPoint?> PickAsync()
    {
        Show();
        PositionOverVirtualScreen();
        Activate();
        Focus();
        Keyboard.Focus(this);
        return _result.Task;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        PositionOverVirtualScreen();
    }

    private void PositionOverVirtualScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        int x = GetSystemMetrics(SmXVirtualScreen);
        int y = GetSystemMetrics(SmYVirtualScreen);
        int width = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen));
        int height = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen));
        SetWindowPos(handle, HwndTopmost, x, y, width, height, SwpShowWindow);
    }

    private static CursorPoint? ReadCursor() =>
        GetCursorPos(out POINT point) ? new CursorPoint(point.X, point.Y) : null;

    private void Complete(CursorPoint? point)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _result.TrySetResult(point);
        try
        {
            Close();
        }
        catch
        {
            // Window may already be closing.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}
