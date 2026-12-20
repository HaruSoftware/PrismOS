using System.Text.Json.Serialization;
using System.Windows.Media;

namespace PrismOS.Models;

public sealed record LightingSettings(
    string ColorHex = "#D8E8FF",
    int Alpha = 100,
    LightingEffect Effect = LightingEffect.Static,
    int PeriodMilliseconds = 1000,
    LightingColorMode ColorMode = LightingColorMode.Fixed)
{
    [JsonIgnore]
    public Color Color => (Color)ColorConverter.ConvertFromString(ColorHex);

    [JsonIgnore]
    public string EffectName => Effect switch
    {
        LightingEffect.Static => "Estática",
        LightingEffect.Breathing => "Respiração",
        LightingEffect.Wave => "Onda",
        LightingEffect.Rainbow => "Arco-íris",
        LightingEffect.Pulse => "Pulsar",
        LightingEffect.ColorCycle => "Ciclo de cores",
        LightingEffect.Comet => "Cometa",
        LightingEffect.Off => "Tudo apagado",
        _ => Effect.ToString()
    };
}
