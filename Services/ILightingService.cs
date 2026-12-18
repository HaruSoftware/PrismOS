using PrismOS.Models;

namespace PrismOS.Services;

public interface ILightingService
{
    IReadOnlyList<LightingDevice> GetDevices();
    IReadOnlyList<LightingDevice> GetDetectedDevices();
    IReadOnlyList<LightingScene> GetScenes();
    void Refresh();
    void AddDevice(LightingDevice device);
    void RemoveDevice(LightingDevice device);
    void SaveScene(LightingScene scene);
    void AssignScene(LightingDevice device, string sceneId);
    void ApplySceneToAll(string sceneId);
}
