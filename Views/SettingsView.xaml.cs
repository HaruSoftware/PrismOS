using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PrismOS.Models;

namespace PrismOS.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    public event Action<ThemeMode>? ThemeSelected;

    public event Action<Color>? AccentColorSelected;

    public event Action<bool>? RunInBackgroundOnCloseChanged;

    public void SetRunInBackgroundOnClose(bool enabled) =>
        RunInBackgroundCheckBox.IsChecked = enabled;

    private void ThemeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeSelector.SelectedItem is not ComboBoxItem { Tag: string modeName } ||
            !Enum.TryParse<ThemeMode>(modeName, out var themeMode))
        {
            return;
        }

        ThemeSelected?.Invoke(themeMode);
    }

    private void AccentColor_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string colorText } ||
            ColorConverter.ConvertFromString(colorText) is not Color accentColor)
        {
            throw new InvalidOperationException("The selected accent color is invalid.");
        }

        AccentColorSelected?.Invoke(accentColor);
    }

    private void RunInBackgroundCheckBox_Changed(object sender, RoutedEventArgs e) =>
        RunInBackgroundOnCloseChanged?.Invoke(RunInBackgroundCheckBox.IsChecked == true);
}
