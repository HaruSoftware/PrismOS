using System.Text.Json.Serialization;
using System.Windows.Media;

namespace PrismOS.Models;

public sealed record LightingScene(
    string Id,
    string Name,
    string Description,
    string ColorHex,
    int Alpha = 100,
    LightingEffect Effect = LightingEffect.Static,
    int PeriodMilliseconds = 1000,
    LightingColorMode ColorMode = LightingColorMode.Fixed)
{
    [JsonPropertyName("Brightness")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyBrightness { get; init; }

    [JsonIgnore]
    public Color Color => (Color)ColorConverter.ConvertFromString(ColorHex);

    [JsonIgnore]
    public Brush ColorBrush => new SolidColorBrush(Color);

    [JsonIgnore]
    public string EffectName => Effect switch
    {
        LightingEffect.Static => "Estática",
        LightingEffect.Breathing => "Respiração",
        LightingEffect.Wave => "Onda",
        LightingEffect.Rainbow => "Arco-íris",
        LightingEffect.Pulse => "Pulsar",
        LightingEffect.ColorCycle => "Ciclo de cores",
        LightingEffect.Sparkle => "Brilho aleatório",
        LightingEffect.Comet => "Cometa",
        _ => Effect.ToString()
    };

    [JsonIgnore]
    public string Summary => $"{EffectName} · {PeriodMilliseconds / 1000d:0.0}s · Alpha {Alpha}%";
}
