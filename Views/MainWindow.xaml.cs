using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PrismOS.Models;
using PrismOS.Services;
using PrismOS.ViewModels;

namespace PrismOS.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var lightingService = new PreviewLightingService();
        DataContext = new LightingViewModel(lightingService);
        DevicesPage.DataContext = new DevicesViewModel(lightingService);
        var themeService = new ThemeService(Application.Current);
        SettingsPage.ThemeSelected += themeService.SetTheme;
        SettingsPage.AccentColorSelected += themeService.SetAccentColor;
        themeService.SetTheme(ThemeMode.System);
        Closed += (_, _) => themeService.Dispose();
    }

    private void ShowLighting_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(LightingPage, "Iluminação", LightingNavButton);
    }

    private void ShowDevices_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(DevicesPage, "Dispositivos", DevicesNavButton);
    }

    private void ShowSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(SettingsPage, "Configurações", SettingsNavButton);
    }

    private void ShowPage(FrameworkElement page, string title, Button activeButton)
    {
        LightingPage.Visibility = page == LightingPage ? Visibility.Visible : Visibility.Collapsed;
        DevicesPage.Visibility = page == DevicesPage ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        LightingNavIndicator.Visibility = activeButton == LightingNavButton ? Visibility.Visible : Visibility.Collapsed;
        DevicesNavIndicator.Visibility = activeButton == DevicesNavButton ? Visibility.Visible : Visibility.Collapsed;
        SettingsNavIndicator.Visibility = activeButton == SettingsNavButton ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = title;
        ActivateNavigationButton(activeButton);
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

    private void ActivateNavigationButton(Button activeButton)
    {
        foreach (var button in new[] { LightingNavButton, DevicesNavButton, SettingsNavButton })
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
        }

        activeButton.SetResourceReference(BackgroundProperty, "NavActiveBrush");
        activeButton.SetResourceReference(ForegroundProperty, "NavActiveTextBrush");
    }
}
