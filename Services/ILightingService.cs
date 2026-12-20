using PrismOS.Models;

namespace PrismOS.Services;

public interface ILightingService
{
    bool IsRamRgbControllerDetected { get; }
    bool IsXpgMemoryInstalled { get; }
    string RamRgbDetectionStatus { get; }
    bool RamRgbControlEnabled { get; }
    LightingSettings GetLightingSettings();
    IReadOnlyList<LightingDevice> GetDevices();
    IReadOnlyList<LightingDevice> GetDetectedDevices();
    void Refresh();
    void AddDevice(LightingDevice device);
    void RemoveDevice(LightingDevice device);
    void ApplyLightingSettings(LightingSettings settings);
    void SetRamRgbControlEnabled(bool enabled);
}
