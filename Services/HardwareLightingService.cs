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
    private const string SupportedBoardName = "B450M Steel Legend";
    private const string SupportedBoardId = "asrock:b450m-steel-legend";
    private const string AddressableDeviceId = "asrock:b450m-steel-legend:argb";

    private static readonly JsonSerializerOptions SceneJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly object _hardwareSync = new();
    private readonly object _applyQueueSync = new();
    private AsrockPolychromeController? _polychromeController;
    private IReadOnlyList<LightingDevice> _devices = [];
    private IReadOnlyList<LightingDevice> _detectedDevices = [];
    private readonly List<LightingDevice> _savedDevices = [];
    private readonly List<LightingScene> _scenes = CreateDefaultScenes();
    private readonly Dictionary<string, DateTimeOffset> _sceneStartedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, System.Windows.Media.Color[]> _lastRenderedColors =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _animationCancellation = new();
    private readonly Task _animationTask;
    private volatile bool _disposed;
    private bool _softwareRenderingRequired;
    private bool _applyTaskScheduled;
    private bool _applyPending;
    private int _renderingGeneration;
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
                        SupportedBoardName,
                        "ASRock",
                        $"{_polychromeController.FirmwareLabel} · {_polychromeController.IntegratedZoneCount} zonas integradas",
                        "\uE7F4",
                        true,
                        100,
                        SupportedBoardId,
                        false,
                        ZoneCount: _polychromeController.IntegratedZoneCount));
                    if (_polychromeController.HasAddressableZone)
                    {
                        detected.Add(new LightingDevice(
                            "LED endereçável da placa-mãe",
                            "ASRock",
                            $"Header ARGB 5 V · {_polychromeController.AddressableLedCount} LEDs",
                            "\uE945",
                            true,
                            100,
                            AddressableDeviceId,
                            false,
                            ZoneCount: 1));
                    }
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
                        Win32Exception win32Exception =>
                            $"Falha SMBus (erro do Windows {win32Exception.NativeErrorCode}): {win32Exception.Message}",
                        NotSupportedException => exception.Message,
                        _ => $"Falha ao conectar: {exception.Message}"
                    };
                    detected.Add(new LightingDevice(
                        SupportedBoardName,
                        "ASRock",
                        status,
                        "\uE7F4",
                        false,
                        0,
                        SupportedBoardId,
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

        if (newlyConnected.Count > 0)
        {
            QueueApplyAssignedScenes();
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
        QueueApplyAssignedScenes();
    }

    public void SaveScene(LightingScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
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
            UpdateSavedDeviceSnapshotLocked();
            SaveSavedDevices();
            SaveScenes();
        }

        QueueApplyAssignedScenes();
    }

    public void AssignScene(LightingDevice device, string sceneId)
    {
        ArgumentNullException.ThrowIfNull(device);
        LightingDevice? updatedDevice;
        lock (_sync)
        {
            var savedIndex = _savedDevices.FindIndex(saved =>
                saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase));
            if (savedIndex < 0)
            {
                return;
            }

            var scene = _scenes.FirstOrDefault(item =>
                item.Id.Equals(sceneId, StringComparison.OrdinalIgnoreCase));
            updatedDevice = _savedDevices[savedIndex] with
            {
                SceneId = scene?.Id ?? string.Empty,
                Brightness = scene?.Alpha ?? 0
            };
            _savedDevices[savedIndex] = updatedDevice;
            UpdateSavedDeviceSnapshotLocked();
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

        QueueApplyAssignedScenes();
    }

    public void ApplySceneToAll(string sceneId)
    {
        lock (_sync)
        {
            var scene = _scenes.FirstOrDefault(item =>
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
            UpdateSavedDeviceSnapshotLocked();
            SaveSavedDevices();
        }
        QueueApplyAssignedScenes();
    }

    private void ApplyAssignedScenes()
    {
        lock (_hardwareSync)
        {
            if (_disposed)
            {
                return;
            }

            _renderingGeneration++;
            _lastRenderedColors.Clear();
            if (_polychromeController is null)
            {
                _softwareRenderingRequired = false;
                return;
            }

            var activeScenes = GetActiveScenes(DateTimeOffset.UtcNow);
            if (activeScenes.Length == 0)
            {
                _softwareRenderingRequired = false;
                return;
            }

            _softwareRenderingRequired = !CanUseNativeMode(activeScenes, _polychromeController);
            var modeConfigured = false;
            foreach (var activeScene in activeScenes)
            {
                try
                {
                    if (_softwareRenderingRequired)
                    {
                        var colors = RenderScene(activeScene, _polychromeController);
                        if (colors.Length == 0)
                        {
                            continue;
                        }

                        _polychromeController.ApplyColors(
                            colors,
                            activeScene.Target,
                            reconfigureStaticMode: !modeConfigured);
                        modeConfigured = true;
                        _lastRenderedColors[activeScene.Device.Id] = colors;
                    }
                    else
                    {
                        ApplyNativeScene(activeScene, _polychromeController, ref modeConfigured);
                    }
                }
                catch (Exception exception)
                {
                    Trace.TraceWarning(
                        $"Could not apply scene '{activeScene.Scene.Name}' to '{activeScene.Device.Name}': {exception.Message}");
                }
            }
        }
    }

    private void QueueApplyAssignedScenes()
    {
        lock (_applyQueueSync)
        {
            if (_disposed)
            {
                return;
            }

            _applyPending = true;
            if (_applyTaskScheduled)
            {
                return;
            }

            _applyTaskScheduled = true;
        }

        _ = Task.Run(ProcessQueuedSceneApplications);
    }

    private void ProcessQueuedSceneApplications()
    {
        while (true)
        {
            lock (_applyQueueSync)
            {
                if (_disposed || !_applyPending)
                {
                    _applyPending = false;
                    _applyTaskScheduled = false;
                    return;
                }

                _applyPending = false;
            }

            try
            {
                ApplyAssignedScenes();
            }
            catch (Exception exception)
            {
                Trace.TraceError($"Could not apply assigned lighting scenes: {exception.Message}");
            }
        }
    }

    private ActiveLightingScene[] GetActiveScenes(DateTimeOffset now)
    {
        var activeScenes = new List<ActiveLightingScene>();
        lock (_sync)
        {
            foreach (var device in _savedDevices.Where(device => device.IsConnected))
            {
                if (!TryGetTarget(device, out var target))
                {
                    continue;
                }

                var scene = _scenes.FirstOrDefault(item =>
                    item.Id.Equals(device.SceneId, StringComparison.OrdinalIgnoreCase));
                if (scene is null)
                {
                    continue;
                }

                if (!_sceneStartedAt.TryGetValue(device.Id, out var startedAt))
                {
                    startedAt = now;
                    _sceneStartedAt[device.Id] = startedAt;
                }

                activeScenes.Add(new ActiveLightingScene(
                    device,
                    scene,
                    (now - startedAt).TotalSeconds,
                    target));
            }
        }

        return activeScenes.ToArray();
    }

    private static bool TryGetTarget(LightingDevice device, out PolychromeZoneTarget target)
    {
        if (device.Id.Equals(AddressableDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            target = PolychromeZoneTarget.Addressable;
            return true;
        }

        if (device.Id.Equals(SupportedBoardId, StringComparison.OrdinalIgnoreCase))
        {
            target = PolychromeZoneTarget.Integrated;
            return true;
        }

        target = default;
        return false;
    }

    private static bool CanUseNativeMode(
        ActiveLightingScene[] activeScenes,
        AsrockPolychromeController controller)
    {
        var firstScene = activeScenes[0].Scene;
        if (controller.HasAddressableZone &&
            (!activeScenes.Any(activeScene => activeScene.Target == PolychromeZoneTarget.Integrated) ||
             !activeScenes.Any(activeScene => activeScene.Target == PolychromeZoneTarget.Addressable)))
        {
            return false;
        }

        if (activeScenes.Any(activeScene =>
                activeScene.Scene.Effect != firstScene.Effect ||
                (firstScene.Effect != LightingEffect.Static &&
                 activeScene.Scene.PeriodMilliseconds != firstScene.PeriodMilliseconds)))
        {
            return false;
        }

        return firstScene.Effect switch
        {
            LightingEffect.Static => true,
            LightingEffect.Breathing or LightingEffect.Pulse => controller.SupportsHardwareBreathing,
            LightingEffect.Wave => controller.SupportsHardwareWave,
            LightingEffect.Rainbow => controller.SupportsHardwareRainbow,
            LightingEffect.ColorCycle => controller.SupportsHardwareColorCycle,
            LightingEffect.Comet => controller.SupportsHardwareComet,
            _ => false
        };
    }

    private static System.Windows.Media.Color[] RenderScene(
        ActiveLightingScene activeScene,
        AsrockPolychromeController controller)
    {
        var scene = activeScene.Scene;
        if (scene.Effect is not LightingEffect.Static)
        {
            scene = scene with { ColorMode = LightingColorMode.Fixed };
        }

        return LightingEffectRenderer.Render(
            scene,
            controller.GetColorCount(activeScene.Target),
            activeScene.ElapsedSeconds);
    }

    private static void ApplyNativeScene(
        ActiveLightingScene activeScene,
        AsrockPolychromeController controller,
        ref bool modeConfigured)
    {
        var scene = activeScene.Scene;
        var target = activeScene.Target;
        var spectrumEffect = scene.Effect is LightingEffect.Rainbow or LightingEffect.ColorCycle;
        var colorScene = scene.Effect == LightingEffect.Static
            ? scene
            : scene with { Effect = LightingEffect.Static, ColorMode = LightingColorMode.Fixed };
        var colors = spectrumEffect
            ? Array.Empty<System.Windows.Media.Color>()
            : LightingEffectRenderer.Render(
                colorScene,
                controller.GetColorCount(target),
                activeScene.ElapsedSeconds);
        if (!spectrumEffect && colors.Length == 0)
        {
            return;
        }

        switch (scene.Effect)
        {
            case LightingEffect.Static:
                controller.ApplyColors(colors, target, reconfigureStaticMode: !modeConfigured);
                modeConfigured = true;
                break;
            case LightingEffect.Breathing:
            case LightingEffect.Pulse:
                controller.ApplyHardwareBreathing(
                    colors,
                    scene.Effect == LightingEffect.Pulse
                        ? (byte)0x02
                        : GetPolychromeBreathingSpeed(scene.PeriodMilliseconds),
                    target);
                modeConfigured = true;
                break;
            case LightingEffect.Wave:
                controller.ApplyHardwareWave(
                    colors,
                    GetPolychromeWaveSpeed(scene.PeriodMilliseconds),
                    target);
                modeConfigured = true;
                break;
            case LightingEffect.Rainbow:
                controller.ApplyHardwareRainbow(
                    GetPolychromeRainbowSpeed(scene.PeriodMilliseconds),
                    target);
                modeConfigured = true;
                break;
            case LightingEffect.ColorCycle:
                controller.ApplyHardwareColorCycle(
                    GetPolychromeColorCycleSpeed(scene.PeriodMilliseconds),
                    target);
                modeConfigured = true;
                break;
            case LightingEffect.Comet:
                controller.ApplyHardwareComet(
                    colors,
                    GetPolychromeCometSpeed(scene.PeriodMilliseconds),
                    target);
                modeConfigured = true;
                break;
        }
    }

    private async Task AnimationLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                int generation;
                lock (_hardwareSync)
                {
                    if (!_softwareRenderingRequired)
                    {
                        continue;
                    }

                    generation = _renderingGeneration;
                }

                var now = DateTimeOffset.UtcNow;
                var activeScenes = GetActiveScenes(now)
                    .Where(activeScene => activeScene.Scene.Effect != LightingEffect.Static)
                    .ToArray();
                foreach (var activeScene in activeScenes)
                {
                    ApplySoftwareFrame(activeScene, generation);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ApplySoftwareFrame(ActiveLightingScene activeScene, int generation)
    {
        lock (_hardwareSync)
        {
            if (!_softwareRenderingRequired ||
                generation != _renderingGeneration ||
                _polychromeController is null)
            {
                return;
            }

            try
            {
                var colors = RenderScene(activeScene, _polychromeController);
                if (colors.Length == 0 ||
                    (_lastRenderedColors.TryGetValue(activeScene.Device.Id, out var previousColors) &&
                     previousColors.SequenceEqual(colors)))
                {
                    return;
                }

                _polychromeController.ApplyColors(colors, activeScene.Target);
                _lastRenderedColors[activeScene.Device.Id] = colors;
            }
            catch (Exception exception)
            {
                Trace.TraceWarning($"Could not animate scene '{activeScene.Scene.Name}' on '{activeScene.Device.Name}': {exception.Message}");
            }
        }
    }

    private sealed record ActiveLightingScene(
        LightingDevice Device,
        LightingScene Scene,
        double ElapsedSeconds,
        PolychromeZoneTarget Target);

    private static byte GetPolychromeBreathingSpeed(int periodMilliseconds)
    {
        const int minimumPeriodMilliseconds = 100;
        const int maximumPeriodMilliseconds = 10_000;
        const int fastestSpeed = 0x02;
        const int slowestSpeed = 0x0A;

        var normalizedPeriod = (Math.Clamp(periodMilliseconds, minimumPeriodMilliseconds, maximumPeriodMilliseconds) -
                                minimumPeriodMilliseconds) /
                               (double)(maximumPeriodMilliseconds - minimumPeriodMilliseconds);
        return (byte)Math.Round(fastestSpeed + normalizedPeriod * (slowestSpeed - fastestSpeed));
    }

    private static byte GetPolychromeWaveSpeed(int periodMilliseconds)
    {
        const int minimumPeriodMilliseconds = 100;
        const int maximumPeriodMilliseconds = 10_000;
        const int fastestSpeed = 0x01;
        const int slowestSpeed = 0x06;

        var normalizedPeriod = (Math.Clamp(periodMilliseconds, minimumPeriodMilliseconds, maximumPeriodMilliseconds) -
                                minimumPeriodMilliseconds) /
                               (double)(maximumPeriodMilliseconds - minimumPeriodMilliseconds);
        return (byte)Math.Round(fastestSpeed + normalizedPeriod * (slowestSpeed - fastestSpeed));
    }

    private static byte GetPolychromeRainbowSpeed(int periodMilliseconds)
    {
        const int minimumPeriodMilliseconds = 100;
        const int maximumPeriodMilliseconds = 10_000;
        const int fastestSpeed = 0x02;
        const int slowestSpeed = 0x12;

        var normalizedPeriod = (Math.Clamp(periodMilliseconds, minimumPeriodMilliseconds, maximumPeriodMilliseconds) -
                                minimumPeriodMilliseconds) /
                               (double)(maximumPeriodMilliseconds - minimumPeriodMilliseconds);
        return (byte)Math.Round(fastestSpeed + normalizedPeriod * (slowestSpeed - fastestSpeed));
    }

    private static byte GetPolychromeColorCycleSpeed(int periodMilliseconds)
    {
        const int minimumPeriodMilliseconds = 100;
        const int maximumPeriodMilliseconds = 10_000;
        const int fastestSpeed = 0x0A;
        const int slowestSpeed = 0xA0;

        var normalizedPeriod = (Math.Clamp(periodMilliseconds, minimumPeriodMilliseconds, maximumPeriodMilliseconds) -
                                minimumPeriodMilliseconds) /
                               (double)(maximumPeriodMilliseconds - minimumPeriodMilliseconds);
        return (byte)Math.Round(fastestSpeed + normalizedPeriod * (slowestSpeed - fastestSpeed));
    }

    private static byte GetPolychromeCometSpeed(int periodMilliseconds)
    {
        const int minimumPeriodMilliseconds = 1_000;
        const int maximumPeriodMilliseconds = 10_000;
        const int fastestSpeed = 0x02;
        const int slowestSpeed = 0x20;

        var normalizedPeriod = (Math.Clamp(periodMilliseconds, minimumPeriodMilliseconds, maximumPeriodMilliseconds) -
                                minimumPeriodMilliseconds) /
                               (double)(maximumPeriodMilliseconds - minimumPeriodMilliseconds);
        return (byte)Math.Round(fastestSpeed + normalizedPeriod * (slowestSpeed - fastestSpeed));
    }

    public void Dispose()
    {
        lock (_applyQueueSync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _applyPending = false;
        }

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
        QueueApplyAssignedScenes();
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

    private void UpdateSavedDeviceSnapshotLocked() =>
        _devices = _savedDevices
            .Select(saved => saved with { IsSaved = true })
            .ToArray();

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
                _scenes.AddRange(savedScenes.Select(scene =>
                {
                    var normalizedScene = scene.LegacyBrightness is { } legacyBrightness
                        ? scene with { Alpha = legacyBrightness, LegacyBrightness = null }
                        : scene;
                    return normalizedScene.Effect == LightingEffect.Sparkle
                        ? normalizedScene with { Effect = LightingEffect.Static }
                        : normalizedScene;
                }));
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
        (board.Product.Contains(SupportedBoardName, StringComparison.OrdinalIgnoreCase) ||
         board.Product.Equals("B450M Legendary", StringComparison.OrdinalIgnoreCase));
}
