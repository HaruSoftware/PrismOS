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

    public IReadOnlyList<LightingDevice> GetDetectedDevices() => [];

    public IReadOnlyList<LightingScene> GetScenes() =>
    [
        new("focus", "Foco", "Luz fria e intensa", "#D8E8FF", 100, LightingEffect.Static, 1000),
        new("relax", "Relaxar", "Tons quentes suaves", "#FFB45F", 82, LightingEffect.Breathing, 4200),
        new("night", "Noite", "Brilho baixo e azul", "#54A8FF", 62, LightingEffect.Wave, 2400),
        new("aurora", "Aurora", "Arco-íris em movimento", "#9B7BFF", 95, LightingEffect.Rainbow, 5000)
    ];

    public void Refresh()
    {
    }

    public void AddDevice(LightingDevice device)
    {
    }

    public void RemoveDevice(LightingDevice device)
    {
    }

    public void SaveScene(LightingScene scene)
    {
    }

    public void AssignScene(LightingDevice device, string sceneId)
    {
    }

    public void ApplySceneToAll(string sceneId)
    {
    }
}
