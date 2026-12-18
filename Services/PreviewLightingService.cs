using PrismOS.Models;

namespace PrismOS.Services;

public sealed class PreviewLightingService : ILightingService
{
    public IReadOnlyList<LightingDevice> GetDevices() =>
    [
        new("Fita LED da mesa", "Philips Hue", "Zona 1", "\uE793", true, 78),
        new("Luminária de mesa", "Prism Lamp", "Zona 2", "\uE7F4", true, 64),
        new("Luz ambiente", "Nanoleaf", "Zona 3", "\uE706", true, 92)
    ];
}
