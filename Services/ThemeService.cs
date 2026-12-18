using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ModernWpf;
using PrismOS.Models;

namespace PrismOS.Services;

public sealed class ThemeService : IDisposable
{
    private const string DarkThemePath = "Resources/Themes/Dark.xaml";
    private const string LightThemePath = "Resources/Themes/Light.xaml";
    private const string PersonalizationKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private readonly Application _application;
    private Color _accentColor = Color.FromRgb(0x79, 0x59, 0xE8);
    private ThemeMode _mode = ThemeMode.System;
    private bool _disposed;

    public ThemeService(Application application)
    {
        _application = application ?? throw new ArgumentNullException(nameof(application));
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void SetTheme(ThemeMode mode)
    {
        _mode = mode;
        ApplyResolvedTheme();
    }

    public void SetAccentColor(Color color)
    {
        if (_accentColor == color)
        {
            return;
        }

        _accentColor = color;
        ApplyAccentResources(IsResolvedThemeLight());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _disposed = true;
    }

    private void ApplyResolvedTheme()
    {
        ThemeManager.Current.ApplicationTheme = _mode switch
        {
            ThemeMode.Light => ModernWpf.ApplicationTheme.Light,
            ThemeMode.Dark => ModernWpf.ApplicationTheme.Dark,
            _ => null
        };

        var useLightTheme = IsResolvedThemeLight();
        var themePath = useLightTheme ? LightThemePath : DarkThemePath;
        var dictionaries = _application.Resources.MergedDictionaries;
        var themeIndex = FindThemeDictionaryIndex(dictionaries);

        if (themeIndex < 0)
        {
            throw new InvalidOperationException("The PrismOS theme dictionary is not registered in App.xaml.");
        }

        dictionaries[themeIndex] = new ResourceDictionary
        {
            Source = new Uri(themePath, UriKind.Relative)
        };

        ApplyAccentResources(useLightTheme);
    }

    private bool IsResolvedThemeLight() => _mode switch
    {
        ThemeMode.Light => true,
        ThemeMode.Dark => false,
        _ => IsSystemUsingLightTheme()
    };

    private void ApplyAccentResources(bool useLightTheme)
    {
        ThemeManager.Current.AccentColor = _accentColor;

        var accentText = Blend(_accentColor, useLightTheme ? Colors.Black : Colors.White, 0.18);
        var accentSoft = Blend(_accentColor, useLightTheme ? Colors.White : Colors.Black, useLightTheme ? 0.9 : 0.76);
        var actionAccent = useLightTheme ? Blend(_accentColor, Colors.Black, 0.12) : _accentColor;

        SetBrush("AccentBrush", _accentColor);
        SetBrush("NavActiveBrush", accentSoft);
        SetBrush("NavActiveTextBrush", accentText);
        SetBrush("NavIndicatorBrush", _accentColor);
        SetBrush("IconTileBrush", accentSoft);
        SetBrush("IconForegroundBrush", accentText);
        SetBrush("AccentSoftBrush", accentSoft);
        SetBrush("AccentTextBrush", accentText);
        SetBrush("ActionAccentBrush", actionAccent);
        SetBrush("ActionAccentBorderBrush", _accentColor);
    }

    private void SetBrush(string key, Color color)
    {
        _application.Resources[key] = new SolidColorBrush(color);
    }

    private static Color Blend(Color color, Color overlay, double amount) =>
        Color.FromRgb(
            (byte)(color.R * (1 - amount) + overlay.R * amount),
            (byte)(color.G * (1 - amount) + overlay.G * amount),
            (byte)(color.B * (1 - amount) + overlay.B * amount));

    private static bool IsSystemUsingLightTheme()
    {
        var value = Registry.GetValue(PersonalizationKey, "AppsUseLightTheme", 0);
        return value is int lightThemeValue && lightThemeValue != 0;
    }

    private static int FindThemeDictionaryIndex(IList<ResourceDictionary> dictionaries)
    {
        for (var index = 0; index < dictionaries.Count; index++)
        {
            var source = dictionaries[index].Source?.OriginalString;
            if (source is not null &&
                source.StartsWith("Resources/Themes/", StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed || _mode != ThemeMode.System)
        {
            return;
        }

        _application.Dispatcher.BeginInvoke(new Action(ApplyResolvedTheme));
    }
}
