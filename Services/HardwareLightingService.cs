using System.ComponentModel;
using System.Management;
using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using PrismOS.Models;

namespace PrismOS.Services;

public sealed class HardwareLightingService : ILightingService, IDisposable
{
    private const string SupportedBoardName = "B450M Steel Legend";
    private const string SupportedBoardId = "asrock:b450m-steel-legend";
    private const string LegacyAddressableDeviceId = "asrock:b450m-steel-legend:argb";
    private const string RamRgbDeviceId = "asrock:ene-dram-rgb";
    private const string XpgMemoryPartNumberPrefix = "AX4U32008G16A";

    private static readonly JsonSerializerOptions LightingSettingsJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly object _hardwareSync = new();
    private AsrockPolychromeController? _polychromeController;
    private IReadOnlyList<LightingDevice> _devices = [];
    private IReadOnlyList<LightingDevice> _detectedDevices = [];
    private readonly List<LightingDevice> _savedDevices = [];
    private LightingSettings _lightingSettings = new("#D8E8FF");
    private EneDramRgbController? _ramRgbController;
    private LogitechG203LightsyncController? _g203Controller;
    private bool _ramDetectionAttempted;
    private int _xpgMemoryModuleCount;
    private string _ramRgbDetectionStatus = string.Empty;
    private volatile bool _ramRgbControlEnabled;
    private volatile bool _disposed;
    private readonly string _storagePath;
    private readonly string _lightingSettingsStoragePath;
    private readonly string _legacyScenesStoragePath;
    private readonly string _ramControlStoragePath;

    public HardwareLightingService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var prismDirectory = Path.Combine(appData, "PrismOS");
        Directory.CreateDirectory(prismDirectory);
        _storagePath = Path.Combine(prismDirectory, "devices.json");
        _lightingSettingsStoragePath = Path.Combine(prismDirectory, "lighting-settings.json");
        _legacyScenesStoragePath = Path.Combine(prismDirectory, "scenes.json");
        _ramControlStoragePath = Path.Combine(prismDirectory, "ram-rgb-control.json");
        LoadLightingSettings();
        LoadSavedDevices();
        LoadRamRgbControlPreference();
        Refresh();
        ApplyLightingSettingsToConnectedDevices();
    }

    public bool IsRamRgbControllerDetected
    {
        get
        {
            lock (_hardwareSync)
            {
                return _ramRgbController is not null;
            }
        }
    }

    public bool RamRgbControlEnabled => _ramRgbControlEnabled;

    public bool IsXpgMemoryInstalled => _xpgMemoryModuleCount > 0;

    public string RamRgbDetectionStatus => _ramRgbDetectionStatus;

    public void SetRamRgbControlEnabled(bool enabled)
    {
        if (_ramRgbControlEnabled == enabled)
        {
            return;
        }

        _ramRgbControlEnabled = enabled;
        SaveRamRgbControlPreference();
        ApplyLightingSettingsToConnectedDevices();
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

    public LightingSettings GetLightingSettings()
    {
        lock (_sync)
        {
            return _lightingSettings;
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
                _ramRgbController = null;
                _ramDetectionAttempted = false;
                _xpgMemoryModuleCount = 0;
                _ramRgbDetectionStatus = string.Empty;
            }

            if (supportedBoard && board is { } supportedBoardInfo)
            {
                try
                {
                    _polychromeController ??= AsrockPolychromeController.Connect(
                        ThirdPartyResourceExtractor.EnsureExtracted());
                    if (!_ramDetectionAttempted)
                    {
                        _ramDetectionAttempted = true;
                        _xpgMemoryModuleCount = GetXpgMemoryModuleCount();
                        if (_xpgMemoryModuleCount > 0)
                        {
                            try
                            {
                                var detection = _polychromeController.DetectDramRgb();
                                _ramRgbController = detection.Controller;
                                _ramRgbDetectionStatus = detection.Status;
                            }
                            catch (Exception ramException) when (
                                ramException is Win32Exception or IOException or InvalidOperationException)
                            {
                                _ramRgbController = null;
                                _ramRgbDetectionStatus =
                                    $"O Windows encontrou {_xpgMemoryModuleCount} módulo(s) XPG, mas a leitura do controlador RGB falhou: {ramException.Message}";
                                Trace.TraceWarning($"Could not detect ENE RAM RGB controller: {ramException.Message}");
                            }
                        }
                    }

                    if (_xpgMemoryModuleCount > 0 && _ramRgbController is null &&
                        string.IsNullOrEmpty(_ramRgbDetectionStatus))
                    {
                        _ramRgbDetectionStatus =
                            $"O Windows encontrou {_xpgMemoryModuleCount} módulo(s) XPG, mas não foi identificada uma assinatura ENE suportada nos canais SMBus.";
                    }
                    else if (_ramRgbController is not null)
                    {
                        _ramRgbDetectionStatus =
                            $"Controlador de RAM identificado: {_ramRgbController.FirmwareLabel}.";
                    }

                    detected.Add(new LightingDevice(
                        SupportedBoardName,
                        "ASRock",
                        $"{_polychromeController.FirmwareLabel} · {_polychromeController.ZoneLabel}" +
                        (_polychromeController.HasAddressableZone
                            ? $" · header ARGB de {_polychromeController.AddressableLedCount} LEDs"
                            : string.Empty),
                        true,
                        100,
                        SupportedBoardId,
                        false,
                        ZoneCount: _polychromeController.ZoneCount,
                        DeviceType: LightingDeviceType.Motherboard));
                    if (_ramRgbController is not null)
                    {
                        var moduleCount = _xpgMemoryModuleCount;
                        var moduleDescription = moduleCount > 0
                            ? $"{moduleCount} módulos"
                            : $"{_ramRgbController.ControllerCount} controlador(es)";
                        detected.Add(new LightingDevice(
                            moduleCount > 0 ? "ADATA XPG Spectrix D35G RGB" : "Memória RGB ENE",
                            moduleCount > 0 ? "ADATA XPG" : "ENE",
                            $"{moduleDescription} · até {_ramRgbController.LedCount} LEDs por módulo · " +
                            _ramRgbController.FirmwareLabel,
                            true,
                            100,
                            RamRgbDeviceId,
                            false,
                            ZoneCount: Math.Max(moduleCount, _ramRgbController.ControllerCount),
                            DeviceType: LightingDeviceType.Memory));
                    }
                }
                catch (Exception exception)
                {
                    _polychromeController?.Dispose();
                    _polychromeController = null;
                    _ramRgbController = null;
                    _ramDetectionAttempted = false;
                    _xpgMemoryModuleCount = 0;
                    _ramRgbDetectionStatus = string.Empty;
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
                        string.Empty,
                        false,
                        0,
                        SupportedBoardId,
                        false,
                        ZoneCount: 0,
                        DeviceType: LightingDeviceType.Motherboard,
                        StatusMessage: status,
                        RequiresAdministrator: exception is Win32Exception { NativeErrorCode: 5 }));
                }
            }
        }

        detected.AddRange(LogitechG203LightsyncController.Detect());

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
                    var refreshed = live with { IsSaved = true, Brightness = _lightingSettings.Alpha };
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
            ApplyLightingSettingsToConnectedDevices();
        }
    }

    public void AddDevice(LightingDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        lock (_sync)
        {
            if (_savedDevices.All(saved => !saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _savedDevices.Add(device with { IsSaved = true, Brightness = _lightingSettings.Alpha });
            }
            UpdateSavedDeviceSnapshotLocked();
            SaveSavedDevices();
        }
        ApplyLightingSettingsToConnectedDevices();
    }

    public void RemoveDevice(LightingDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (_sync)
        {
            _savedDevices.RemoveAll(saved => saved.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase));
            SaveSavedDevices();
        }
        DisposeControlledG203IfRemoved(device.Id);
        ApplyLightingSettingsToConnectedDevices();
    }

    public void ApplyLightingSettings(LightingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalizedSettings = NormalizeLightingSettings(settings);
        lock (_sync)
        {
            _lightingSettings = normalizedSettings;
            for (var deviceIndex = 0; deviceIndex < _savedDevices.Count; deviceIndex++)
            {
                _savedDevices[deviceIndex] = _savedDevices[deviceIndex] with { Brightness = normalizedSettings.Alpha };
            }
            UpdateSavedDeviceSnapshotLocked();
            SaveSavedDevices();
            SaveLightingSettings();
        }

        ApplyLightingSettingsToConnectedDevices();
    }

    private void ApplyLightingSettingsToConnectedDevices()
    {
        bool applyToBoard;
        bool applyToRam;
        string? g203DeviceId;
        LightingSettings settings;
        lock (_sync)
        {
            applyToBoard = _savedDevices.Any(device =>
                device.IsConnected && device.Id.Equals(SupportedBoardId, StringComparison.OrdinalIgnoreCase));
            applyToRam = _ramRgbControlEnabled && _savedDevices.Any(device =>
                device.IsConnected && device.Id.Equals(RamRgbDeviceId, StringComparison.OrdinalIgnoreCase));
            g203DeviceId = _savedDevices.FirstOrDefault(device =>
                device.IsConnected &&
                device.Id.StartsWith("logitech:g203-lightsync:", StringComparison.OrdinalIgnoreCase))?.Id;
            settings = _lightingSettings;
        }

        lock (_hardwareSync)
        {
            if (_disposed)
            {
                return;
            }

            if (applyToBoard && _polychromeController is not null)
            {
                try
                {
                    ApplyNativeSettings(settings, _polychromeController);
                }
                catch (Exception exception)
                {
                    Trace.TraceWarning($"Could not apply global lighting to the motherboard: {exception.Message}");
                }
            }

            if (applyToRam && _ramRgbController is not null)
            {
                try
                {
                    _ramRgbController.ApplySettings(settings);
                }
                catch (Exception exception)
                {
                    Trace.TraceWarning($"Could not apply global lighting to RAM: {exception.Message}");
                }
            }

            if (g203DeviceId is not null)
            {
                try
                {
                    if (_g203Controller is null ||
                        !_g203Controller.DeviceId.Equals(g203DeviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        DisposeG203Controller();
                        _g203Controller = LogitechG203LightsyncController.Connect(g203DeviceId);
                    }

                    _g203Controller.ApplySettings(settings);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or InvalidOperationException or
                        TimeoutException or Win32Exception)
                {
                    Trace.TraceWarning($"Could not apply global lighting to the Logitech G203 LIGHTSYNC: {exception.Message}");
                    DisposeG203Controller();
                }
            }
            else
            {
                DisposeG203Controller();
            }
        }
    }

    private static void ApplyNativeSettings(
        LightingSettings settings,
        AsrockPolychromeController controller)
    {
        var spectrumEffect = settings.Effect is LightingEffect.Rainbow or LightingEffect.ColorCycle;
        var colorSettings = settings.Effect is LightingEffect.Static or LightingEffect.Off
            ? settings
            : settings with { Effect = LightingEffect.Static, ColorMode = LightingColorMode.Fixed };
        var colors = spectrumEffect
            ? Array.Empty<System.Windows.Media.Color>()
            : LightingEffectRenderer.Render(
                colorSettings,
                controller.GetColorCount(),
                0);
        if (!spectrumEffect && colors.Length == 0)
        {
            return;
        }

        switch (settings.Effect)
        {
            case LightingEffect.Static:
            case LightingEffect.Off:
                controller.ApplyColors(colors);
                break;
            case LightingEffect.Breathing:
            case LightingEffect.Pulse:
                controller.ApplyHardwareBreathing(
                    colors,
                    settings.Effect == LightingEffect.Pulse
                        ? (byte)0x02
                        : GetPolychromeBreathingSpeed(settings.PeriodMilliseconds));
                break;
            case LightingEffect.Wave:
                controller.ApplyHardwareWave(
                    colors,
                    GetPolychromeWaveSpeed(settings.PeriodMilliseconds));
                break;
            case LightingEffect.Rainbow:
                controller.ApplyHardwareRainbow(
                    GetPolychromeRainbowSpeed(settings.PeriodMilliseconds));
                break;
            case LightingEffect.ColorCycle:
                controller.ApplyHardwareColorCycle(
                    GetPolychromeColorCycleSpeed(settings.PeriodMilliseconds));
                break;
            case LightingEffect.Comet:
                controller.ApplyHardwareComet(
                    colors,
                    GetPolychromeCometSpeed(settings.PeriodMilliseconds));
                break;
        }
    }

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
        lock (_hardwareSync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeG203Controller();
            _polychromeController?.Dispose();
            _polychromeController = null;
            _ramRgbController = null;
        }
    }

    private void DisposeControlledG203IfRemoved(string deviceId)
    {
        lock (_hardwareSync)
        {
            if (!string.Equals(_g203Controller?.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            DisposeG203Controller();
        }
    }

    private void DisposeG203Controller()
    {
        if (_g203Controller is null)
        {
            return;
        }

        try
        {
            _g203Controller.Dispose();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException or
                TimeoutException or Win32Exception)
        {
            Trace.TraceWarning($"Could not close the Logitech G203 LIGHTSYNC connection: {exception.Message}");
        }
        finally
        {
            _g203Controller = null;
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
                var migratedLegacyDevice = false;
                foreach (var device in saved)
                {
                    var normalized = device.Id.Equals(LegacyAddressableDeviceId, StringComparison.OrdinalIgnoreCase)
                        ? device with { Id = SupportedBoardId }
                        : device;
                    if (normalized.DeviceType == LightingDeviceType.Other)
                    {
                        normalized = normalized with
                        {
                            DeviceType = normalized.Id.Equals(SupportedBoardId, StringComparison.OrdinalIgnoreCase)
                                ? LightingDeviceType.Motherboard
                                : normalized.Id.Equals(RamRgbDeviceId, StringComparison.OrdinalIgnoreCase)
                                    ? LightingDeviceType.Memory
                                    : LightingDeviceType.Other
                        };
                    }
                    migratedLegacyDevice |= normalized.Id != device.Id;
                    var existingIndex = _savedDevices.FindIndex(existing =>
                        existing.Id.Equals(normalized.Id, StringComparison.OrdinalIgnoreCase));
                    if (existingIndex < 0)
                    {
                        _savedDevices.Add(normalized with { IsSaved = true });
                    }
                    else
                    {
                        _savedDevices[existingIndex] = normalized with { IsSaved = true };
                    }
                }

                if (migratedLegacyDevice || _savedDevices.Count != saved.Count)
                {
                    SaveSavedDevices();
                }
            }
        }
        catch
        {
            _savedDevices.Clear();
            Trace.TraceError("Could not load the saved PrismOS device list.");
        }
    }

    private void LoadRamRgbControlPreference()
    {
        try
        {
            if (File.Exists(_ramControlStoragePath))
            {
                _ramRgbControlEnabled = JsonSerializer.Deserialize<bool>(
                    File.ReadAllText(_ramControlStoragePath));
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _ramRgbControlEnabled = false;
            Trace.TraceWarning($"Could not load the RAM RGB safety preference: {exception.Message}");
        }
    }

    private void SaveRamRgbControlPreference()
    {
        try
        {
            File.WriteAllText(_ramControlStoragePath, JsonSerializer.Serialize(_ramRgbControlEnabled));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceError($"Could not persist the RAM RGB safety preference: {exception.Message}");
        }
    }

    private static int GetXpgMemoryModuleCount()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT PartNumber FROM Win32_PhysicalMemory");
            using var modules = searcher.Get();
            var count = 0;
            foreach (ManagementObject item in modules)
            {
                using (item)
                {
                    if (item["PartNumber"]?.ToString()?.Contains(
                            XpgMemoryPartNumberPrefix,
                            StringComparison.OrdinalIgnoreCase) == true)
                    {
                        count++;
                    }
                }
            }

            return count;
        }
        catch (ManagementException exception)
        {
            Trace.TraceWarning($"Could not read the installed RAM model from WMI: {exception.Message}");
            return 0;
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

    private void LoadLightingSettings()
    {
        try
        {
            if (File.Exists(_lightingSettingsStoragePath))
            {
                var savedSettings = JsonSerializer.Deserialize<LightingSettings>(
                    File.ReadAllText(_lightingSettingsStoragePath),
                    LightingSettingsJsonOptions);
                if (savedSettings is not null)
                {
                    _lightingSettings = NormalizeLightingSettings(savedSettings);
                }
                return;
            }

            if (File.Exists(_legacyScenesStoragePath))
            {
                var legacyScenes = JsonSerializer.Deserialize<List<LegacyLightingScene>>(
                    File.ReadAllText(_legacyScenesStoragePath),
                    LightingSettingsJsonOptions);
                var legacyDevices = File.Exists(_storagePath)
                    ? JsonSerializer.Deserialize<List<LegacyLightingDevice>>(File.ReadAllText(_storagePath))
                    : null;
                var boardSceneId = legacyDevices?.FirstOrDefault(device =>
                    device.Id.Equals(SupportedBoardId, StringComparison.OrdinalIgnoreCase) ||
                    device.Id.Equals(LegacyAddressableDeviceId, StringComparison.OrdinalIgnoreCase))?.SceneId;
                var assignedScene = legacyScenes?.FirstOrDefault(scene =>
                    scene.Id.Equals(boardSceneId, StringComparison.OrdinalIgnoreCase));
                if (assignedScene is not null)
                {
                    _lightingSettings = NormalizeLightingSettings(new LightingSettings(
                        assignedScene.ColorHex,
                        assignedScene.LegacyBrightness ?? assignedScene.Alpha,
                        assignedScene.Effect == LightingEffect.Sparkle
                            ? LightingEffect.Static
                            : assignedScene.Effect,
                        assignedScene.PeriodMilliseconds,
                        assignedScene.ColorMode));
                }
            }

            SaveLightingSettings();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or
                FormatException or InvalidOperationException)
        {
            _lightingSettings = new("#D8E8FF");
            Trace.TraceWarning($"Could not load PrismOS lighting settings; defaults will be used: {exception.Message}");
        }
    }

    private void SaveLightingSettings()
    {
        try
        {
            var json = JsonSerializer.Serialize(_lightingSettings, LightingSettingsJsonOptions);
            File.WriteAllText(_lightingSettingsStoragePath, json);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceError($"Could not persist PrismOS lighting settings: {exception.Message}");
        }
    }

    private static LightingSettings NormalizeLightingSettings(LightingSettings settings)
    {
        var color = ColorConverter.ConvertFromString(settings.ColorHex) is Color parsedColor
            ? $"#{parsedColor.R:X2}{parsedColor.G:X2}{parsedColor.B:X2}"
            : throw new FormatException("A cor de iluminação salva é inválida.");
        var effect = Enum.IsDefined(settings.Effect) && settings.Effect != LightingEffect.Sparkle
            ? settings.Effect
            : LightingEffect.Static;
        var colorMode = effect is LightingEffect.Rainbow or LightingEffect.ColorCycle
            ? LightingColorMode.FullColor
            : effect == LightingEffect.Static && Enum.IsDefined(settings.ColorMode)
                ? settings.ColorMode
                : LightingColorMode.Fixed;

        return settings with
        {
            ColorHex = color,
            Alpha = Math.Clamp(settings.Alpha, 0, 100),
            Effect = effect,
            PeriodMilliseconds = Math.Clamp(settings.PeriodMilliseconds, 100, 10_000),
            ColorMode = colorMode
        };
    }

    private sealed record LegacyLightingScene(
        string Id,
        string Name,
        string Description,
        string ColorHex,
        int Alpha = 100,
        LightingEffect Effect = LightingEffect.Static,
        int PeriodMilliseconds = 1000,
        LightingColorMode ColorMode = LightingColorMode.Fixed)
    {
        [JsonPropertyName("Brightness")]
        public int? LegacyBrightness { get; init; }
    }

    private sealed record LegacyLightingDevice(string Id = "", string SceneId = "");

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
