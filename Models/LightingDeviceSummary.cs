namespace PrismOS.Models;

public sealed record LightingDeviceSummary(
    string Name,
    string Manufacturer,
    string ConnectionLabel,
    string SceneName,
    bool IsConnected);
