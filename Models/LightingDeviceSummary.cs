namespace PrismOS.Models;

public sealed record LightingDeviceSummary(
    string Name,
    string Manufacturer,
    string EffectName,
    string ConnectionLabel,
    bool IsConnected);
