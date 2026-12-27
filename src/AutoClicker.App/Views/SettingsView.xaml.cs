using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App.Views;

public partial class SettingsView : UserControl
{
    private bool? _wide;

    public SettingsView()
    {
        InitializeComponent();

        // UIA: ComboBoxItem containers otherwise surface the item type name ("ThemeOptionViewModel").
        // Name each realized container from its option ("Nord, Coding Dark") when the list opens or containers generate.
        ThemeCombo.DropDownOpened += (_, _) => Dispatcher.BeginInvoke(new Action(ApplyThemeItemAutomationNames), DispatcherPriority.Loaded);
        ThemeCombo.ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (ThemeCombo.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated)
            {
                ApplyThemeItemAutomationNames();
            }
        };
    }

    /// <summary>Sets AutomationProperties.Name on the realized theme ComboBoxItem containers.</summary>
    private void ApplyThemeItemAutomationNames()
    {
        if (ThemeCombo.ItemContainerGenerator is null)
        {
            return;
        }

        var count = ThemeCombo.Items.Count;
        for (var i = 0; i < count; i++)
        {
            if (ThemeCombo.ItemContainerGenerator.ContainerFromIndex(i) is not ComboBoxItem container)
            {
                continue;
            }

            var option = ThemeCombo.Items[i] as ThemeOptionViewModel ?? container.DataContext as ThemeOptionViewModel;
            if (option is not null)
            {
                AutomationProperties.SetName(container, option.AutomationName);
            }
        }
    }

    private void SettingsRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= 960.0;
        if (_wide == wide)
        {
            return;
        }

        _wide = wide;
        ApplyLayout(wide);
    }

    /// <summary>
    /// Workbench Settings grid: at content width >= 960 the 12-column grid holds Appearance (5) + Global hotkeys (7)
    /// on row 1 and Application (5) + Data (7) on row 2; below 960 everything stacks in one column.
    /// </summary>
    private void ApplyLayout(bool wide)
    {
        if (wide)
        {
            Place(AppearancePane, 0, 0, 5, new Thickness(0, 0, 6, 0));
            Place(HotkeysPane, 0, 6, 6, new Thickness(6, 0, 0, 0));
            Place(ApplicationPane, 1, 0, 5, new Thickness(0, 12, 6, 0));
            Place(DataPane, 1, 6, 6, new Thickness(6, 12, 0, 0));
        }
        else
        {
            Place(AppearancePane, 0, 0, 12, new Thickness(0));
            Place(HotkeysPane, 1, 0, 12, new Thickness(0, 12, 0, 0));
            Place(ApplicationPane, 2, 0, 12, new Thickness(0, 12, 0, 0));
            Place(DataPane, 3, 0, 12, new Thickness(0, 12, 0, 0));
        }
    }

    private static void Place(FrameworkElement element, int row, int column, int columnSpan, Thickness margin)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
        element.Margin = margin;
    }
}
