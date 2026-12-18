using System.Windows;
using System.Windows.Input;
using PrismOS.Models;
using PrismOS.Services;
using PrismOS.ViewModels;

namespace PrismOS.Views;

public partial class MainWindow : Window
{
    private ThemeService? _themeService;

    public MainWindow()
    {
        InitializeComponent();

        var lightingService = new PreviewLightingService();
        DataContext = new LightingViewModel(lightingService);
        DevicesPage.DataContext = new DevicesViewModel(lightingService);
        var themeService = new ThemeService(Application.Current);
        _themeService = themeService;
        themeService.SetTheme(ThemeMode.System);
        Closed += (_, _) => themeService.Dispose();
    }

    private void ThemeSelector_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_themeService is null ||
            ThemeSelector.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string modeName } ||
            !Enum.TryParse<ThemeMode>(modeName, out var themeMode))
        {
            return;
        }

        _themeService.SetTheme(themeMode);
    }

    private void ShowLighting_Click(object sender, RoutedEventArgs e)
    {
        LightingPage.Visibility = Visibility.Visible;
        DevicesPage.Visibility = Visibility.Collapsed;
        LightingNavIndicator.Visibility = Visibility.Visible;
        DevicesNavIndicator.Visibility = Visibility.Collapsed;
        PageTitle.Text = "Iluminação";
        ActivateNavigationButton(LightingNavButton, DevicesNavButton);
    }

    private void ShowDevices_Click(object sender, RoutedEventArgs e)
    {
        LightingPage.Visibility = Visibility.Collapsed;
        DevicesPage.Visibility = Visibility.Visible;
        LightingNavIndicator.Visibility = Visibility.Collapsed;
        DevicesNavIndicator.Visibility = Visibility.Visible;
        PageTitle.Text = "Dispositivos";
        ActivateNavigationButton(DevicesNavButton, LightingNavButton);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private static void ActivateNavigationButton(
        System.Windows.Controls.Button activeButton,
        System.Windows.Controls.Button inactiveButton)
    {
        inactiveButton.ClearValue(BackgroundProperty);
        inactiveButton.ClearValue(ForegroundProperty);
        activeButton.SetResourceReference(BackgroundProperty, "NavActiveBrush");
        activeButton.SetResourceReference(ForegroundProperty, "NavActiveTextBrush");
    }
}
