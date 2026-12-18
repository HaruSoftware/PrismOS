namespace PrismOS.Models;

public sealed record LightingDevice(
    string Name,
    string Manufacturer,
    string Zone,
    string IconGlyph,
    bool IsConnected,
    int Brightness,
    string Id = "",
    bool IsSaved = false,
    string SceneId = "",
    int ZoneCount = 1)
{
    public string ConnectionLabel => IsConnected ? "Conectado" : "Desconectado";
}
