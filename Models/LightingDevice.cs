namespace PrismOS.Models;

public sealed record LightingDevice(
    string Name,
    string Manufacturer,
    string Zone,
    bool IsConnected,
    int Brightness,
    string Id = "",
    bool IsSaved = false,
    int ZoneCount = 1,
    LightingDeviceType DeviceType = LightingDeviceType.Other,
    string StatusMessage = "",
    bool RequiresAdministrator = false)
{
    public string ConnectionLabel => IsConnected ? "Conectado" : "Desconectado";

    public string StatusLabel => ConnectionLabel;

    public bool HasStatusMessage => !RequiresAdministrator && !string.IsNullOrWhiteSpace(StatusMessage);

    public bool HasHardwareDetails => !string.IsNullOrWhiteSpace(Zone);

    public string ComponentTypeName => DeviceType switch
    {
        LightingDeviceType.Motherboard => "Placa-mãe",
        LightingDeviceType.Memory => "Memória RAM",
        LightingDeviceType.Mouse => "Mouse",
        LightingDeviceType.Keyboard => "Teclado",
        _ => "Componente"
    };
}
