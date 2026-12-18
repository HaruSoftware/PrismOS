using PrismOS.Models;

namespace PrismOS.Services;

public interface ILightingService
{
    IReadOnlyList<LightingDevice> GetDevices();
}
