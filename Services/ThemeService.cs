using System.Windows;
using Microsoft.Win32;
using PrismOS.Models;

namespace PrismOS.Services;

public sealed class ThemeService : IDisposable
{
    private const string DarkThemePath = "Resources/Themes/Dark.xaml";
    private const string LightThemePath = "Resources/Themes/Light.xaml";
    private const string PersonalizationKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private readonly Application _application;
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
        var useLightTheme = _mode switch
        {
            ThemeMode.Light => true,
            ThemeMode.Dark => false,
            _ => IsSystemUsingLightTheme()
        };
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
    }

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
