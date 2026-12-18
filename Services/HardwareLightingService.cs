using System.ComponentModel;
using System.Management;
using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrismOS.Models;

namespace PrismOS.Services;

public sealed class HardwareLightingService : ILightingService, IDisposable
{
    private static readonly JsonSerializerOptions SceneJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly object _hardwareSync = new();
    private AsrockPolychromeController? _polychromeController;
    private IReadOnlyList<LightingDevice> _devices = [];
    private IReadOnlyList<LightingDevice> _detectedDevices = [];
    private readonly List<LightingDevice> _savedDevices = [];
    private readonly List<LightingScene> _scenes = CreateDefaultScenes();
    private readonly Dictionary<string, DateTimeOffset> _sceneStartedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _animationCancellation = new();
    private readonly Task _animationTask;
    private bool _disposed;
    private readonly string _storagePath;
    private readonly string _scenesStoragePath;

    public HardwareLightingService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var prismDirectory = Path.Combine(appData, "PrismOS");
        Directory.CreateDirectory(prismDirectory);
        _storagePath = Path.Combine(prismDirectory, "devices.json");
        _scenesStoragePath = Path.Combine(prismDirectory, "scenes.json");
        LoadSavedDevices();
        LoadScenes();
        Refresh();
        RestoreSavedScenes();
        _animationTask = Task.Run(() => AnimationLoopAsync(_animationCancellation.Token));
    }

    public IReadOnlyList<LightingDevice> GetDevices()
    {
        lock (_sync)
        {
            return _devices;
        }
    }

    public IReadOnlyList<LightingDevice> GetDetectedDevices()
    {
        lock (_sync)
        {
            return _detectedDevices;
        }
    }

    public IReadOnlyList<LightingScene> GetScenes()
    {
        lock (_sync)
        {
            return _scenes.ToArray();
        }
    }

    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        var detected = new List<LightingDevice>();
        var board = GetMotherboard();
        var supportedBoard = board is { } boardInfo && IsSupportedBoard(boardInfo);

        lock (_hardwareSync)
        {
            if (!supportedBoard && _polychromeController is not null)
            {
                _polychromeController.Dispose();
                _polychromeController = null;
            }

            if (supportedBoard && board is { } supportedBoardInfo)
            {
                try
                {
                    _polychromeController ??= AsrockPolychromeController.Connect(
                        Path.Combine(AppContext.BaseDirectory, "Resources", "ThirdParty"));
                    detected.Add(new LightingDevice(
                        supportedBoardInfo.Product,
                        "ASRock",
                        $"{_polychromeController.FirmwareLabel} · {_polychromeController.ZoneLabel}",
                        "\uE7F4",
                        true,
                        100,
                        "asrock:b450m-steel-legend",
                        false,
                        ZoneCount: _polychromeController.ZoneCount));
                }
                catch (Exception exception)
                {
                    _polychromeController?.Dispose();
                    _polychromeController = null;
                    Trace.TraceWarning($"Could not connect to the ASRock Polychrome controller: {exception.Message}");
                    var status = exception switch
                    {
                        Win32Exception { NativeErrorCode: 5 } => "Acesso negado: abra o PrismOS como administrador",
                        Win32Exception { NativeErrorCode: 1223 } => "Instalação do PawnIO cancelada",
                        NotSupportedException => exception.Message,
                        _ => "Controlador indisponível; consulte o log do PrismOS"
                    };
                    detected.Add(new LightingDevice(
                        supportedBoardInfo.Product,
                        "ASRock",
                        status,
                        "\uE7F4",
                        false,
                        0,
                        "asrock:b450m-steel-legend",
                        false,
                        ZoneCount: 0));
                }
            }
        }

        var newlyConnected = new List<LightingDevice>();
        lock (_sync)
        {
            for (var index = 0; index < _savedDevices.Count; index++)
            {
                var saved = _savedDevices[index];
                var live = detected.FirstOrDefault(device =>
                    device.Id.Equals(saved.Id, StringComparison.OrdinalIgnoreCase));
                if (live is null)
                {
                    _savedDevices[index] = saved with { IsConnected = false };
                }
                else
                {
                    var refreshed = live with { IsSaved = true, Brightness = saved.Brightness, SceneId = saved.SceneId };
                    _savedDevices[index] = refreshed;
                    if (!saved.IsConnected)
                    {
                        newlyConnected.Add(refreshed);
                    }
                }
            }

            var savedWithState = _savedDevices
                .Select(saved => saved with { IsSaved = true })
                .ToList();
            var discoveredOnly = detected
                .Where(device => savedWithState.All(saved => !saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            _detectedDevices = discoveredOnly;
            _devices = savedWithState.Count == 0
                ? []
                : savedWithState;
        }

        foreach (var device in newlyConnected)
        {
            var scene = GetScenes().FirstOrDefault(item =>
                item.Id.Equals(device.SceneId, StringComparison.OrdinalIgnoreCase));
            if (scene is not null)
            {
                ApplyScene(device, scene, 0);
            }
        }
    }

    public void AddDevice(LightingDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        lock (_sync)
        {
            if (_savedDevices.All(saved => !saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _savedDevices.Add(device with { IsSaved = true });
            }
            SaveSavedDevices();
        }

        Refresh();
    }

    public void RemoveDevice(LightingDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (_sync)
        {
            _savedDevices.RemoveAll(saved => saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase));
            _sceneStartedAt.Remove(device.Id);
            SaveSavedDevices();
        }
        Refresh();
    }

    public void SaveScene(LightingScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        LightingDevice[] assignedDevices;
        lock (_sync)
        {
            var index = _scenes.FindIndex(existing =>
                existing.Id.Equals(scene.Id, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                _scenes.Add(scene);
            }
            else
            {
                _scenes[index] = scene;
            }

            var now = DateTimeOffset.UtcNow;
            for (var deviceIndex = 0; deviceIndex < _savedDevices.Count; deviceIndex++)
            {
                var device = _savedDevices[deviceIndex];
                if (!device.SceneId.Equals(scene.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _savedDevices[deviceIndex] = device with { Brightness = scene.Alpha };
                _sceneStartedAt[device.Id] = now;
            }
            assignedDevices = _savedDevices
                .Where(device => device.SceneId.Equals(scene.Id, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            SaveSavedDevices();
            SaveScenes();
        }

        foreach (var device in assignedDevices.Where(device => device.IsConnected))
        {
            ApplyScene(device, scene, 0);
        }
    }

    public void AssignScene(LightingDevice device, string sceneId)
    {
        ArgumentNullException.ThrowIfNull(device);
        LightingDevice? updatedDevice;
        LightingScene? scene;
        lock (_sync)
        {
            var savedIndex = _savedDevices.FindIndex(saved =>
                saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase));
            if (savedIndex < 0)
            {
                return;
            }

            scene = _scenes.FirstOrDefault(item =>
                item.Id.Equals(sceneId, StringComparison.OrdinalIgnoreCase));
            updatedDevice = _savedDevices[savedIndex] with
            {
                SceneId = scene?.Id ?? string.Empty,
                Brightness = scene?.Alpha ?? 0
            };
            _savedDevices[savedIndex] = updatedDevice;
            if (scene is null)
            {
                _sceneStartedAt.Remove(updatedDevice.Id);
            }
            else
            {
                _sceneStartedAt[updatedDevice.Id] = DateTimeOffset.UtcNow;
            }
            SaveSavedDevices();
        }

        if (scene is not null && updatedDevice.IsConnected)
        {
            ApplyScene(updatedDevice, scene, 0);
        }
        Refresh();
    }

    public void ApplySceneToAll(string sceneId)
    {
        LightingScene? scene;
        LightingDevice[] devices;
        lock (_sync)
        {
            scene = _scenes.FirstOrDefault(item =>
                item.Id.Equals(sceneId, StringComparison.OrdinalIgnoreCase));
            if (scene is null)
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            for (var index = 0; index < _savedDevices.Count; index++)
            {
                _savedDevices[index] = _savedDevices[index] with
                {
                    SceneId = scene.Id,
                    Brightness = scene.Alpha
                };
                _sceneStartedAt[_savedDevices[index].Id] = now;
            }
            SaveSavedDevices();
            devices = _savedDevices.Where(device => device.IsConnected).ToArray();
        }

        foreach (var device in devices)
        {
            ApplyScene(device, scene, 0);
        }
        Refresh();
    }

    private void ApplyScene(LightingDevice device, LightingScene scene, double elapsedSeconds)
    {
        if (!device.IsConnected ||
            !device.Id.Equals("asrock:b450m-steel-legend", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_hardwareSync)
        {
            if (_polychromeController is null)
            {
                return;
            }

            try
            {
                var colors = LightingEffectRenderer.Render(
                    scene,
                    _polychromeController.RenderedLedCount,
                    elapsedSeconds);
                if (colors.Length == 0)
                {
                    return;
                }

                _polychromeController.ApplyColors(colors);
            }
            catch (Exception exception)
            {
                Trace.TraceWarning($"Could not apply scene '{scene.Name}' to '{device.Name}': {exception.Message}");
            }
        }
    }

    private void ApplyAnimationFrame(LightingDevice device, LightingScene scene, double elapsedSeconds)
    {
        lock (_hardwareSync)
        {
            if (_polychromeController is null)
            {
                return;
            }

            try
            {
                var colors = LightingEffectRenderer.Render(
                    scene,
                    _polychromeController.RenderedLedCount,
                    elapsedSeconds);
                if (colors.Length > 0)
                {
                    _polychromeController.ApplyColors(colors);
                }
            }
            catch (Exception exception)
            {
                Trace.TraceWarning($"Could not animate scene '{scene.Name}' on '{device.Name}': {exception.Message}");
            }
        }
    }

    private async Task AnimationLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var now = DateTimeOffset.UtcNow;
                (LightingDevice Device, LightingScene Scene, double ElapsedSeconds)[] activeScenes;
                lock (_sync)
                {
                    activeScenes = _savedDevices
                        .Where(device => device.IsConnected)
                        .Select(device =>
                        {
                            var scene = _scenes.FirstOrDefault(item =>
                                item.Id.Equals(device.SceneId, StringComparison.OrdinalIgnoreCase));
                            if (scene is null || scene.Effect == LightingEffect.Static)
                            {
                                return (device, scene, 0d);
                            }

                            if (!_sceneStartedAt.TryGetValue(device.Id, out var startedAt))
                            {
                                startedAt = now;
                                _sceneStartedAt[device.Id] = startedAt;
                            }

                            return (device, scene, (now - startedAt).TotalSeconds);
                        })
                        .Where(item => item.scene is not null && item.scene.Effect != LightingEffect.Static)
                        .Select(item => (item.device, item.scene!, item.Item3))
                        .ToArray();
                }

                foreach (var (device, scene, elapsedSeconds) in activeScenes)
                {
                    ApplyAnimationFrame(device, scene, elapsedSeconds);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _animationCancellation.Cancel();
        try
        {
            _animationTask.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }
        lock (_hardwareSync)
        {
            _polychromeController?.Dispose();
            _polychromeController = null;
        }
        _animationCancellation.Dispose();
    }

    private void RestoreSavedScenes()
    {
        var scenes = GetScenes();
        foreach (var device in GetDevices().Where(item => item.IsConnected))
        {
            var scene = scenes.FirstOrDefault(item =>
                item.Id.Equals(device.SceneId, StringComparison.OrdinalIgnoreCase));
            if (scene is not null)
            {
                ApplyScene(device, scene, 0);
            }
        }
    }

    private void LoadSavedDevices()
    {
        try
        {
            if (!File.Exists(_storagePath))
            {
                return;
            }

            var json = File.ReadAllText(_storagePath);
            var saved = JsonSerializer.Deserialize<List<LightingDevice>>(json);
            if (saved is not null)
            {
                _savedDevices.AddRange(saved.Select(device => device with { IsSaved = true }));
            }
        }
        catch
        {
            _savedDevices.Clear();
            Trace.TraceError("Could not load the saved PrismOS device list.");
        }
    }

    private void SaveSavedDevices()
    {
        try
        {
            var json = JsonSerializer.Serialize(_savedDevices);
            File.WriteAllText(_storagePath, json);
        }
        catch
        {
            Trace.TraceError("Could not persist the PrismOS device list.");
        }
    }

    private void LoadScenes()
    {
        try
        {
            if (!File.Exists(_scenesStoragePath))
            {
                return;
            }

            var json = File.ReadAllText(_scenesStoragePath);
            var savedScenes = JsonSerializer.Deserialize<List<LightingScene>>(json, SceneJsonOptions);
            if (savedScenes is not null)
            {
                _scenes.Clear();
                _scenes.AddRange(savedScenes.Select(scene => scene.LegacyBrightness is { } legacyBrightness
                    ? scene with { Alpha = legacyBrightness, LegacyBrightness = null }
                    : scene));
            }
        }
        catch
        {
            _scenes.Clear();
            _scenes.AddRange(CreateDefaultScenes());
            Trace.TraceError("Could not load saved PrismOS scenes; built-in scenes were restored.");
        }
    }

    private void SaveScenes()
    {
        try
        {
            var json = JsonSerializer.Serialize(_scenes, SceneJsonOptions);
            File.WriteAllText(_scenesStoragePath, json);
        }
        catch
        {
            Trace.TraceError("Could not persist the PrismOS scenes.");
        }
    }

    private static List<LightingScene> CreateDefaultScenes() =>
    [
        new("focus", "Foco", "Luz fria e intensa", "#D8E8FF", 100, LightingEffect.Static, 1000),
        new("relax", "Relaxar", "Tons quentes suaves", "#FFB45F", 82, LightingEffect.Breathing, 4200),
        new("night", "Noite", "Brilho baixo e azul", "#54A8FF", 62, LightingEffect.Wave, 2400),
        new("aurora", "Aurora", "Arco-íris em movimento", "#9B7BFF", 95, LightingEffect.Rainbow, 5000)
    ];

    private static (string Manufacturer, string Product)? GetMotherboard()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (var item in searcher.Get())
            {
                var manufacturer = item["Manufacturer"]?.ToString() ?? "Desconhecido";
                var product = item["Product"]?.ToString() ?? "Placa-mãe";
                return (manufacturer, product);
            }
        }
        catch
        {
            Trace.TraceWarning("Windows Management Instrumentation could not read the motherboard model.");
        }

        return null;
    }

    private static bool IsSupportedBoard((string Manufacturer, string Product) board) =>
        board.Manufacturer.Contains("ASRock", StringComparison.OrdinalIgnoreCase) &&
        board.Product.Contains("B450M Steel Legend", StringComparison.OrdinalIgnoreCase);
}
