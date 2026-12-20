using PrismOS.Models;

namespace PrismOS.Services;

public sealed class PreviewLightingService : ILightingService
{
    private LightingSettings _lightingSettings = new();

    public bool IsRamRgbControllerDetected => false;
    public bool IsXpgMemoryInstalled => false;
    public string RamRgbDetectionStatus => string.Empty;
    public bool RamRgbControlEnabled => false;

    public LightingSettings GetLightingSettings() => _lightingSettings;

    public IReadOnlyList<LightingDevice> GetDevices() =>
    [
        new("Fita LED da mesa", "Philips Hue", "Zona 1", true, 78),
        new("Luminária de mesa", "Prism Lamp", "Zona 2", true, 64),
        new("Luz ambiente", "Nanoleaf", "Zona 3", true, 92)
    ];

    public IReadOnlyList<LightingDevice> GetDetectedDevices() => [];

    public void Refresh()
    {
    }

    public void AddDevice(LightingDevice device)
    {
    }

    public void RemoveDevice(LightingDevice device)
    {
    }

    public void ApplyLightingSettings(LightingSettings settings) => _lightingSettings = settings;

    public void SetRamRgbControlEnabled(bool enabled)
    {
    }
}
