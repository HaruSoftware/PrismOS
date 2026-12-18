namespace PrismOS.Models;

public sealed record LightingDevice(
    string Name,
    string Manufacturer,
    string Zone,
    string IconGlyph,
    bool IsConnected,
    int Brightness)
{
    public string ConnectionLabel => IsConnected ? "Conectado" : "Desconectado";
}
