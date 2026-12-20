using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace PrismOS.Services;

public sealed class AppPreferences
{
    private readonly string _storagePath;
    private bool _runInBackgroundOnClose = true;

    public AppPreferences()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var prismDirectory = Path.Combine(appData, "PrismOS");
        Directory.CreateDirectory(prismDirectory);
        _storagePath = Path.Combine(prismDirectory, "app-preferences.json");

        if (!File.Exists(_storagePath))
        {
            return;
        }

        try
        {
            var settings = JsonSerializer.Deserialize<PersistedPreferences>(File.ReadAllText(_storagePath));
            _runInBackgroundOnClose = settings?.RunInBackgroundOnClose ?? true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning($"Could not load PrismOS preferences; defaults will be used: {exception.Message}");
        }
    }

    public bool RunInBackgroundOnClose => _runInBackgroundOnClose;

    public void SetRunInBackgroundOnClose(bool enabled)
    {
        if (_runInBackgroundOnClose == enabled)
        {
            return;
        }

        _runInBackgroundOnClose = enabled;
        try
        {
            var settings = new PersistedPreferences { RunInBackgroundOnClose = enabled };
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(settings));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceError($"Could not persist PrismOS preferences: {exception.Message}");
        }
    }

    private sealed class PersistedPreferences
    {
        public bool RunInBackgroundOnClose { get; set; } = true;
    }
}
