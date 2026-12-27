using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App.Views;

public partial class ClickerView : UserControl
{
    private readonly StackPanel _combinedStack = new();
    private LayoutViewModel? _layout;
    private MainViewModel? _main;

    public ClickerView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(new Action(ScrollLogToEnd), DispatcherPriority.Background);
            }
        };
    }

    private void ClickerKeyField_Click(object sender, RoutedEventArgs e)
    {
        (DataContext as ClickerViewModel)?.BeginKeyCapture();
    }

    private async void ClickerPickPoint_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ClickerViewModel vm)
        {
            return;
        }

        var point = await ScreenPointPicker.PickAsync();
        if (point is { } picked)
        {
            vm.ApplyPickedFixedPoint(picked.X, picked.Y);
        }
    }

    private void ClickerView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ClickerViewModel vm || !vm.IsCapturingKey)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            vm.CancelKeyCapture();
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey > 0)
        {
            vm.ApplyCapturedKey(virtualKey);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var main = Window.GetWindow(this)?.DataContext as MainViewModel;
        if (main is not null && !ReferenceEquals(_main, main))
        {
            if (_main is not null)
            {
                _main.LogEntries.CollectionChanged -= OnLogChanged;
            }

            _main = main;
            _main.LogEntries.CollectionChanged += OnLogChanged;
        }

        var layout = main?.Layout;
        if (!ReferenceEquals(layout, _layout))
        {
            if (_layout is not null)
            {
                _layout.PropertyChanged -= OnLayoutChanged;
            }

            _layout = layout;
            if (_layout is not null)
            {
                _layout.PropertyChanged += OnLayoutChanged;
            }
        }

        ApplyLayout();
        ScrollLogToEnd();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_layout is not null)
        {
            _layout.PropertyChanged -= OnLayoutChanged;
            _layout = null;
        }

        if (_main is not null)
        {
            _main.LogEntries.CollectionChanged -= OnLogChanged;
            _main = null;
        }
    }

    private void OnLayoutChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LayoutViewModel.Mode) or null or "")
        {
            ApplyLayout();
        }
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (IsVisible)
        {
            Dispatcher.BeginInvoke(new Action(ScrollLogToEnd), DispatcherPriority.Background);
        }
    }

    private void ScrollLogToEnd()
    {
        try
        {
            LogScroll.ScrollToEnd();
        }
        catch
        {
            // Ignore scroll failures while the view is unloading.
        }
    }

    /// <summary>
    /// >= 900 DIP: Configuration (58%) and Monitor (42%) are independent scrolling panes.
    /// &lt; 900 DIP: one scrolling column (Configuration then Monitor) below the compact live strip.
    /// </summary>
    private void ApplyLayout()
    {
        var compact = _layout?.IsCompact ?? false;

        CompactStrip.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;

        ConfigScroll.Content = null;
        MonitorScroll.Content = null;
        _combinedStack.Children.Clear();

        if (compact)
        {
            ConfigScroll.Visibility = Visibility.Collapsed;
            MonitorScroll.Visibility = Visibility.Visible;
            Grid.SetColumn(MonitorScroll, 0);
            Grid.SetColumnSpan(MonitorScroll, 3);
            MonitorScroll.Margin = new Thickness(12, 10, 12, 16);
            ColConfig.Width = new GridLength(0);
            ColGap.Width = new GridLength(0);
            ColMonitor.Width = new GridLength(1, GridUnitType.Star);

            ConfigPane.Margin = new Thickness(0);
            MonitorPane.Margin = new Thickness(0, 12, 0, 0);
            _combinedStack.Children.Add(ConfigPane);
            _combinedStack.Children.Add(MonitorPane);
            MonitorScroll.Content = _combinedStack;
        }
        else
        {
            ConfigScroll.Visibility = Visibility.Visible;
            Grid.SetColumn(ConfigScroll, 0);
            Grid.SetColumnSpan(ConfigScroll, 1);
            ConfigScroll.Margin = new Thickness(16, 14, 0, 16);

            Grid.SetColumn(MonitorScroll, 2);
            Grid.SetColumnSpan(MonitorScroll, 1);
            MonitorScroll.Margin = new Thickness(0, 14, 16, 16);

            ColConfig.Width = new GridLength(58, GridUnitType.Star);
            ColGap.Width = new GridLength(12);
            ColMonitor.Width = new GridLength(42, GridUnitType.Star);

            ConfigPane.Margin = new Thickness(0);
            MonitorPane.Margin = new Thickness(0);
            ConfigScroll.Content = ConfigPane;
            MonitorScroll.Content = MonitorPane;
        }
    }
}
