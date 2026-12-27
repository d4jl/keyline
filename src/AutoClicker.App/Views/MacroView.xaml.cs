using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AutoClicker.App.Controls;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App.Views;

public partial class MacroView : UserControl
{
    private const string ActionDragFormat = "AutoClicker.MacroAction";

    private LayoutViewModel? _layout;
    private MacroViewModel? _observedVm;

    // Timeline 2.0 drag state
    private MacroActionViewModel? _dragCandidate;
    private Point _dragStart;
    private MacroActionViewModel? _draggedAction;
    private InsertionAdorner? _dropAdorner;
    private AdornerLayer? _dropLayer;
    private int _dropIndex = -1;

    // Plain click on an already multi-selected row keeps the block for a possible drag; a mouse-up without
    // dragging collapses the selection to that single row.
    private MacroActionViewModel? _pendingCollapse;

    public MacroView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;

        // Expose a descriptive UIA name for every generated timeline row container.
        TimelineList.ItemContainerGenerator.StatusChanged += OnTimelineContainersChanged;

        // If focus leaves the view (title bar, tabs, tray) while a key is being captured, cancel cleanly.
        LostKeyboardFocus += (_, e) =>
        {
            if (DataContext is not MacroViewModel vm || vm.CapturingAction is null)
            {
                return;
            }

            if (e.NewFocus is Visual visual && IsAncestorOf(visual))
            {
                return;
            }

            vm.EndKeyCapture();
        };
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachToViewModel(e.NewValue as MacroViewModel);
    }

    private void AttachToViewModel(MacroViewModel? vm)
    {
        if (ReferenceEquals(_observedVm, vm))
        {
            return;
        }

        if (_observedVm is not null)
        {
            _observedVm.Actions.CollectionChanged -= OnActionsCollectionChanged;
        }

        _dragCandidate = null;
        _pendingCollapse = null;
        _draggedAction = null;

        _observedVm = vm;
        if (_observedVm is not null)
        {
            _observedVm.Actions.CollectionChanged += OnActionsCollectionChanged;
        }
    }

    private void OnTimelineContainersChanged(object? sender, EventArgs e)
    {
        if (TimelineList.ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated)
        {
            return;
        }

        for (var i = 0; i < TimelineList.Items.Count; i++)
        {
            if (TimelineList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem container)
            {
                container.SetBinding(
                    AutomationProperties.NameProperty,
                    new Binding(nameof(MacroActionViewModel.AccessibleName)) { Mode = BindingMode.OneWay });
            }
        }
    }

    private void OnActionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_observedVm is null || !_observedVm.IsRecordingActive || TimelineList.Items.Count == 0)
        {
            return;
        }

        // Keep the newest captured row visible while recording (and new rows arrive).
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_observedVm is not null && _observedVm.IsRecordingActive && TimelineList.Items.Count > 0)
            {
                TimelineList.ScrollIntoView(TimelineList.Items[TimelineList.Items.Count - 1]);
            }
        }), DispatcherPriority.Loaded);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachToViewModel(DataContext as MacroViewModel);

        var layout = (Window.GetWindow(this)?.DataContext as MainViewModel)?.Layout;
        if (ReferenceEquals(layout, _layout))
        {
            ApplyLayout();
            return;
        }

        if (_layout is not null)
        {
            _layout.PropertyChanged -= OnLayoutChanged;
        }

        _layout = layout;
        if (_layout is not null)
        {
            _layout.PropertyChanged += OnLayoutChanged;
        }

        ApplyLayout();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_layout is not null)
        {
            _layout.PropertyChanged -= OnLayoutChanged;
            _layout = null;
        }

        RemoveDropAdorner();
    }

    private void OnLayoutChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LayoutViewModel.Mode) or null or "")
        {
            ApplyLayout();
        }
    }

    // ------------------------------------------------------------------
    // Responsive layout: wide 3 panes, medium explorer + main column, compact selector strip
    // ------------------------------------------------------------------

    private void ApplyLayout()
    {
        var mode = _layout?.Mode ?? LayoutMode.Wide;
        var compact = mode == LayoutMode.Compact;
        var medium = mode == LayoutMode.Medium;
        var wide = mode == LayoutMode.Wide;

        CompactLibraryPane.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        LibraryPane.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        InspectorScroll.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;

        LibraryCol.Width = new GridLength(compact ? 0 : medium ? 220 : 240);
        LibraryGap.Width = new GridLength(compact ? 0 : 12);
        MainCol.Width = new GridLength(1, GridUnitType.Star);
        InspectorGap.Width = new GridLength(wide ? 12 : 0);
        InspectorCol.Width = new GridLength(wide ? 300 : 0);

        Grid.SetRow(LibraryPane, 1);
        Grid.SetColumn(LibraryPane, 0);
        LibraryPane.Margin = new Thickness(16, 14, 0, 16);

        Grid.SetRow(MainScroll, 1);
        if (compact)
        {
            Grid.SetColumn(MainScroll, 0);
            Grid.SetColumnSpan(MainScroll, 5);
            MainScroll.Margin = new Thickness(12, 10, 12, 16);
        }
        else if (medium)
        {
            Grid.SetColumn(MainScroll, 2);
            Grid.SetColumnSpan(MainScroll, 1);
            MainScroll.Margin = new Thickness(12, 14, 16, 16);
        }
        else
        {
            Grid.SetColumn(MainScroll, 2);
            Grid.SetColumnSpan(MainScroll, 1);
            MainScroll.Margin = new Thickness(0, 14, 0, 16);
        }

        Grid.SetRow(InspectorScroll, 1);
        Grid.SetColumn(InspectorScroll, 4);
        InspectorScroll.Margin = new Thickness(0, 14, 16, 16);

        TimelinePanel.Margin = new Thickness(0, 0, 0, wide ? 0 : 12);
        InspectorPanel.Margin = new Thickness(0);

        AttachPanels(mode);
    }

    private void AttachPanels(LayoutMode mode)
    {
        MainScroll.Content = null;
        InspectorScroll.Content = null;
        CombinedPanel.Children.Clear();

        if (mode == LayoutMode.Wide)
        {
            MainScroll.Content = TimelinePanel;
            InspectorScroll.Content = InspectorPanel;
        }
        else
        {
            CombinedPanel.Children.Add(TimelinePanel);
            CombinedPanel.Children.Add(InspectorPanel);
            MainScroll.Content = CombinedPanel;
        }
    }

    // ------------------------------------------------------------------
    // Row selection helpers
    // ------------------------------------------------------------------

    private void ActionField_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is MacroActionViewModel action && DataContext is MacroViewModel vm)
        {
            vm.SelectedAction = action;
        }
    }

    /// <summary>Ends a text-edit coalescing burst so the next edit in that field becomes its own Undo step.</summary>
    private void EditField_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        (DataContext as MacroViewModel)?.NotifyEditBoundary();
    }

    private void KeyField_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: MacroActionViewModel action } && DataContext is MacroViewModel vm)
        {
            vm.BeginKeyCapture(action);
        }
    }

    private void HoldKeyField_Click(object sender, RoutedEventArgs e)
    {
        (DataContext as MacroViewModel)?.BeginHoldKeyCapture();
    }

    private async void PickPoint_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: MacroActionViewModel action } || DataContext is not MacroViewModel vm)
        {
            return;
        }

        var point = await ScreenPointPicker.PickAsync();
        if (point is { } picked)
        {
            vm.ApplyPickedFixedPoint(action, picked);
        }
    }

    private void AddActionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    // ------------------------------------------------------------------
    // Timeline 2.0: key capture (next key edits the action; modifier keys are valid targets)
    // ------------------------------------------------------------------

    private void MacroView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MacroViewModel vm)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // 0) Hold-key target capture owns every key while active (including Shift/Ctrl/Alt modifiers).
        if (vm.IsCapturingHoldKey)
        {
            e.Handled = true;
            if (key == Key.Escape)
            {
                vm.CancelHoldKeyCapture();
                return;
            }

            var holdVk = KeyInterop.VirtualKeyFromKey(key);
            if (holdVk > 0)
            {
                vm.ApplyHoldKeyCapturedKey(holdVk);
            }

            return;
        }

        // 1) Timeline key capture ("Press a key…") owns every key while active (including modifiers).
        if (vm.CapturingAction is { } action)
        {
            e.Handled = true;

            if (key == Key.Escape)
            {
                vm.EndKeyCapture();
                return;
            }

            var virtualKey = KeyInterop.VirtualKeyFromKey(key);
            if (virtualKey <= 0)
            {
                return;
            }

            vm.EndKeyCapture();
            action.ApplyCapturedKey(virtualKey);
            return;
        }

        // 2) TextBox / ComboBox keep their own text editing undo, copy, paste and delete behaviour.
        if (IsTextInputFocused() || IsHotkeyCaptureActive())
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var ctrl = (modifiers & ModifierKeys.Control) != 0;
        var alt = (modifiers & ModifierKeys.Alt) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;

        // Ctrl+Z: during actual Recording it undoes the last captured action; otherwise macro edit Undo.
        if (ctrl && !alt && key == Key.Z && !shift)
        {
            if (vm.IsRecordingBannerVisible)
            {
                vm.UndoLastRecordedAction();
            }
            else if (vm.UndoCommand.CanExecute(null))
            {
                vm.UndoCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        // Ctrl+Y or Ctrl+Shift+Z: Redo.
        if (ctrl && !alt && ((key == Key.Y && !shift) || (key == Key.Z && shift)))
        {
            if (vm.RedoCommand.CanExecute(null))
            {
                vm.RedoCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        // Timeline-scoped editing shortcuts only fire while focus is inside the timeline pane (not in the
        // Explorer library or Inspector controls, where Delete/Ctrl+D would be surprising and destructive).
        var inTimeline = IsFocusInTimeline();

        if (ctrl && !alt && !shift && key == Key.C)
        {
            if (inTimeline && vm.CopyActionsCommand.CanExecute(null))
            {
                vm.CopyActionsCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (ctrl && !alt && !shift && key == Key.V)
        {
            if (inTimeline && vm.PasteActionsCommand.CanExecute(null))
            {
                vm.PasteActionsCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (ctrl && !alt && !shift && key == Key.D)
        {
            if (inTimeline && vm.DuplicateSelectedActionsCommand.CanExecute(null))
            {
                vm.DuplicateSelectedActionsCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (!ctrl && !alt && !shift && key is Key.Delete or Key.Back)
        {
            if (inTimeline && vm.DeleteSelectedActionsCommand.CanExecute(null))
            {
                vm.DeleteSelectedActionsCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (!ctrl && !alt && key == Key.Escape && !shift)
        {
            if (inTimeline && (vm.HasActionSelection || vm.HasSelectedAction))
            {
                vm.ClearActionSelection();
                e.Handled = true;
            }

            return;
        }

        if (alt && !ctrl && key is Key.Up or Key.Down && vm.IsRecordedSelected)
        {
            // Alt+Up / Alt+Down moves the selected action(s) one slot (preserving relative order).
            var delta = key == Key.Up ? -1 : 1;
            if (inTimeline && vm.HasActionSelection)
            {
                vm.MoveSelectedActions(delta);
                e.Handled = true;
            }

            return;
        }
    }

    /// <summary>True when keyboard focus is inside the timeline pane (rows, toolbar or selection strip).</summary>
    private bool IsFocusInTimeline()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return false;
        }

        var current = focused;
        var guard = 0;
        while (current is not null && guard++ < 128)
        {
            if (ReferenceEquals(current, TimelinePanel))
            {
                return true;
            }

            if (ReferenceEquals(current, this))
            {
                return false;
            }

            current = GetParent(current);
        }

        return false;
    }

    /// <summary>True when keyboard focus is inside a TextBox / editable ComboBox (their native editing keys win).</summary>
    private bool IsTextInputFocused()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return false;
        }

        var current = focused;
        var guard = 0;
        while (current is not null && !ReferenceEquals(current, this) && guard++ < 64)
        {
            if (current is TextBoxBase or PasswordBox or ComboBox or ComboBoxItem)
            {
                return true;
            }

            current = GetParent(current);
        }

        return false;
    }

    /// <summary>True while a HotkeyCaptureBox in the inspector is listening for a new trigger (it owns all keys).</summary>
    private bool IsHotkeyCaptureActive()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return false;
        }

        var current = focused;
        var guard = 0;
        while (current is not null && !ReferenceEquals(current, this) && guard++ < 64)
        {
            if (current is HotkeyCaptureBox box)
            {
                return HasActiveCaptureButton(box);
            }

            current = GetParent(current);
        }

        return false;

        static bool HasActiveCaptureButton(DependencyObject root)
        {
            // HotkeyCaptureBox marks its capture button with Tag="on" while listening for a new hotkey.
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is Button button && button.Tag is string tag && tag == "on")
                {
                    return true;
                }

                if (HasActiveCaptureButton(child))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void MacroView_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MacroViewModel vm || vm.CapturingAction is not { } action)
        {
            return;
        }

        var button = FindAncestor<Button>(e.OriginalSource as DependencyObject);
        if (button is not null && ReferenceEquals(button.DataContext, action))
        {
            // Clicking the same key field again keeps capture active.
            return;
        }

        vm.EndKeyCapture();
    }

    // ------------------------------------------------------------------
    // Timeline 2.0: drag reorder
    // ------------------------------------------------------------------

    private void ActionRow_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        _pendingCollapse = null;
        if (sender is not FrameworkElement row || DataContext is not MacroViewModel vm)
        {
            return;
        }

        if (row.DataContext is not MacroActionViewModel action)
        {
            return;
        }

        // Interactive controls (TextBox / ComboBox / buttons) keep their behaviour and just update the primary row.
        var interactive = IsInteractiveElement(e.OriginalSource as DependencyObject, row);
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var wasInMulti = vm.IsActionSelected(action) && vm.SelectedActionCount > 1;

        vm.HandleActionPointerDown(action, ctrl, shift, interactive);

        if (interactive)
        {
            return;
        }

        // Chrome clicks are owned by the editor so the ListBox cannot collapse our multi-selection.
        e.Handled = true;
        if (!ctrl && !shift && wasInMulti)
        {
            _pendingCollapse = action;
        }

        // Move keyboard focus to the timeline list so editor shortcuts (Ctrl+Z, Ctrl+C, Delete, Alt+Up…) work.
        TimelineList.Focus();

        if (!action.CanEdit)
        {
            return;
        }

        _dragCandidate = action;
        _dragStart = e.GetPosition(TimelineList);
    }

    private void ActionRow_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is null)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragCandidate = null;
            _pendingCollapse = null;
            return;
        }

        if (!_dragCandidate.CanEdit)
        {
            _dragCandidate = null;
            _pendingCollapse = null;
            return;
        }

        var position = e.GetPosition(TimelineList);
        if (Math.Abs(position.X - _dragStart.X) < 6 && Math.Abs(position.Y - _dragStart.Y) < 6)
        {
            return;
        }

        var action = _dragCandidate;
        _dragCandidate = null;
        _pendingCollapse = null;
        _draggedAction = action;
        try
        {
            DragDrop.DoDragDrop(TimelineList, new DataObject(ActionDragFormat, action), DragDropEffects.Move);
        }
        finally
        {
            _draggedAction = null;
            RemoveDropAdorner();
        }
    }

    private void ActionRow_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        var pending = _pendingCollapse;
        _pendingCollapse = null;
        if (pending is not null && DataContext is MacroViewModel vm)
        {
            vm.CollapseSelectionTo(pending);
        }
    }

    private void TimelineList_DragOver(object sender, DragEventArgs e)
    {
        if (_draggedAction is null || !e.Data.GetDataPresent(ActionDragFormat))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        _dropIndex = ComputeDropIndex(e.GetPosition(TimelineList));
        ShowDropAdorner(_dropIndex);
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void TimelineList_DragLeave(object sender, DragEventArgs e)
    {
        var position = e.GetPosition(TimelineList);
        if (position.X < 0 || position.Y < 0 || position.X > TimelineList.ActualWidth || position.Y > TimelineList.ActualHeight)
        {
            RemoveDropAdorner();
        }
    }

    private void TimelineList_Drop(object sender, DragEventArgs e)
    {
        var dragged = _draggedAction;
        if (dragged is null || !e.Data.GetDataPresent(ActionDragFormat))
        {
            RemoveDropAdorner();
            return;
        }

        var insertIndex = ComputeDropIndex(e.GetPosition(TimelineList));
        RemoveDropAdorner();
        _pendingCollapse = null;
        e.Handled = true;
        e.Effects = DragDropEffects.Move;

        if (DataContext is MacroViewModel vm)
        {
            // A dragged row that is part of a multi-selection moves the whole selected block in order.
            vm.MoveSelectionForDrop(dragged, insertIndex);
        }
    }

    /// <summary>Returns the insertion slot (0..count) for the pointer position relative to action rows.</summary>
    private int ComputeDropIndex(Point position)
    {
        var count = TimelineList.Items.Count;
        if (count == 0)
        {
            return 0;
        }

        for (var i = 0; i < count; i++)
        {
            if (TimelineList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
            {
                continue;
            }

            var top = container.TranslatePoint(new Point(0, 0), TimelineList).Y;
            if (position.Y < top + container.ActualHeight / 2.0)
            {
                return i;
            }
        }

        return count;
    }

    private void ShowDropAdorner(int index)
    {
        _dropLayer = AdornerLayer.GetAdornerLayer(TimelineList);
        if (_dropLayer is null)
        {
            return;
        }

        var count = TimelineList.Items.Count;
        double y;
        if (count == 0)
        {
            y = 2;
        }
        else if (index < count && TimelineList.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement next)
        {
            y = next.TranslatePoint(new Point(0, 0), TimelineList).Y;
        }
        else if (TimelineList.ItemContainerGenerator.ContainerFromIndex(count - 1) is FrameworkElement last)
        {
            y = last.TranslatePoint(new Point(0, last.ActualHeight), TimelineList).Y;
        }
        else
        {
            y = 2;
        }

        if (_dropAdorner is null || _dropLayer.GetAdorners(TimelineList)?.Contains(_dropAdorner) != true)
        {
            var brush = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.DodgerBlue;
            _dropAdorner = new InsertionAdorner(TimelineList, y, brush);
            _dropLayer.Add(_dropAdorner);
        }
        else
        {
            _dropAdorner.SetY(y);
        }
    }

    private void RemoveDropAdorner()
    {
        if (_dropAdorner is not null)
        {
            try
            {
                _dropLayer?.Remove(_dropAdorner);
            }
            catch
            {
                // Ignore adorner removal races.
            }

            _dropAdorner = null;
        }

        _dropLayer = null;
        _dropIndex = -1;
    }

    // ------------------------------------------------------------------
    // Visual tree helpers
    // ------------------------------------------------------------------

    private static bool IsInteractiveElement(DependencyObject? source, FrameworkElement row)
    {
        var current = source;
        var guard = 0;
        while (current is not null && !ReferenceEquals(current, row) && guard++ < 64)
        {
            if (current is TextBoxBase or ButtonBase or ComboBox or ComboBoxItem or ScrollBar or Thumb)
            {
                return true;
            }

            current = GetParent(current);
        }

        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        var guard = 0;
        while (current is not null && guard++ < 256)
        {
            if (current is T typed)
            {
                return typed;
            }

            current = GetParent(current);
        }

        return null;
    }

    private static DependencyObject? GetParent(DependencyObject current) =>
        current is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current);
}
