using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using PrismOS.Models;
using PrismOS.Services;
using PrismOS.ViewModels;

namespace PrismOS.Views;

public partial class MainWindow : Window
{
    private readonly LightingViewModel _lightingViewModel;
    private readonly DevicesViewModel _devicesViewModel;
    private readonly AppPreferences _appPreferences;
    private readonly Forms.ContextMenuStrip _trayContextMenu;
    private readonly Forms.NotifyIcon _trayIcon;
    private bool _isExiting;

    public MainWindow()
    {
        InitializeComponent();

        _appPreferences = new AppPreferences();
        SettingsPage.SetRunInBackgroundOnClose(_appPreferences.RunInBackgroundOnClose);
        SettingsPage.RunInBackgroundOnCloseChanged += _appPreferences.SetRunInBackgroundOnClose;
        _trayContextMenu = new Forms.ContextMenuStrip();
        _trayContextMenu.Items.Add("Abrir PrismOS", null, (_, _) => RestoreFromTray());
        _trayContextMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayContextMenu.Items.Add("Sair", null, (_, _) => ExitFromTray());
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = Drawing.SystemIcons.Application,
            Text = "PrismOS - executando em segundo plano",
            ContextMenuStrip = _trayContextMenu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        var lightingService = new HardwareLightingService();
        _lightingViewModel = new LightingViewModel(lightingService);
        _devicesViewModel = new DevicesViewModel(lightingService);
        DataContext = _lightingViewModel;
        DevicesPage.DataContext = _devicesViewModel;
        SettingsPage.DataContext = _devicesViewModel;

        var themeService = new ThemeService(Application.Current);
        SettingsPage.ThemeSelected += themeService.SetTheme;
        SettingsPage.AccentColorSelected += themeService.SetAccentColor;
        themeService.SetTheme(ThemeMode.System);
        Application.Current.SessionEnding += Application_SessionEnding;
        Closed += (_, _) =>
        {
            Application.Current.SessionEnding -= Application_SessionEnding;
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayContextMenu.Dispose();
            themeService.Dispose();
            lightingService.Dispose();
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && !_isExiting && _appPreferences.RunInBackgroundOnClose)
        {
            e.Cancel = true;
            _trayIcon.Visible = true;
            Hide();
            return;
        }

        _trayIcon.Visible = false;
    }

    private void ShowOverview_Click(object sender, RoutedEventArgs e)
    {
        _lightingViewModel.RefreshData();
        ShowPage(OverviewPage, "Visão geral", OverviewNavButton);
    }

    private void ShowLighting_Click(object sender, RoutedEventArgs e)
    {
        _lightingViewModel.RefreshData();
        ShowPage(LightingPage, "Iluminação", LightingNavButton);
    }

    private void ShowDevices_Click(object sender, RoutedEventArgs e)
    {
        _devicesViewModel.Refresh();
        ShowPage(DevicesPage, "Dispositivos", DevicesNavButton);
    }

    private void ShowSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(SettingsPage, "Configurações", SettingsNavButton);
    }

    private void ShowPage(FrameworkElement page, string title, Button activeButton)
    {
        OverviewPage.Visibility = page == OverviewPage ? Visibility.Visible : Visibility.Collapsed;
        LightingPage.Visibility = page == LightingPage ? Visibility.Visible : Visibility.Collapsed;
        DevicesPage.Visibility = page == DevicesPage ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        OverviewNavIndicator.Visibility = activeButton == OverviewNavButton ? Visibility.Visible : Visibility.Collapsed;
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

    private void RestoreFromTray()
    {
        _trayIcon.Visible = false;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitFromTray()
    {
        _isExiting = true;
        Close();
    }

    private void Application_SessionEnding(object? sender, SessionEndingCancelEventArgs e) =>
        _isExiting = true;

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void ActivateNavigationButton(Button activeButton)
    {
        foreach (var button in new[] { OverviewNavButton, LightingNavButton, DevicesNavButton, SettingsNavButton })
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
        }

        activeButton.SetResourceReference(BackgroundProperty, "NavActiveBrush");
        activeButton.SetResourceReference(ForegroundProperty, "NavActiveTextBrush");
    }
}
