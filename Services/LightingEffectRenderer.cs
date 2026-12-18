using PrismOS.Models;
using System.Windows.Media;

namespace PrismOS.Services;

public static class LightingEffectRenderer
{
    public static Color[] Render(LightingScene scene, int ledCount, double elapsedSeconds)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (ledCount <= 0)
        {
            return [];
        }

        var periodSeconds = Math.Clamp(scene.PeriodMilliseconds, 100, 60_000) / 1000d;
        var phase = PositiveModulo(elapsedSeconds / periodSeconds, 1);
        var baseColor = scene.Color;
        var alpha = Math.Clamp(scene.Alpha, 0, 100) / 100d;
        var rendered = new Color[ledCount];

        for (var index = 0; index < ledCount; index++)
        {
            var position = index / (double)ledCount;
            var intensity = 1d;
            var color = baseColor;

            switch (scene.Effect)
            {
                case LightingEffect.Breathing:
                    intensity = 0.08 + 0.92 * (0.5 - 0.5 * Math.Cos(Math.Tau * phase));
                    break;
                case LightingEffect.Wave:
                    intensity = 0.08 + 0.92 * Math.Max(0, Math.Sin(Math.Tau * (position - phase)));
                    break;
                case LightingEffect.Rainbow:
                    color = FromHsv(PositiveModulo(position + phase, 1));
                    break;
                case LightingEffect.Pulse:
                    intensity = 0.03 + 0.97 * Math.Pow(Math.Max(0, Math.Sin(Math.Tau * phase)), 4);
                    break;
                case LightingEffect.ColorCycle:
                    color = FromHsv(phase);
                    break;
                case LightingEffect.Sparkle:
                    if (Random.Shared.NextDouble() > 0.94)
                    {
                        color = FromHsv(Random.Shared.NextDouble());
                        intensity = 1;
                    }
                    else
                    {
                        intensity = 0.12;
                    }
                    break;
                case LightingEffect.Comet:
                    var head = phase * ledCount;
                    var distance = PositiveModulo(head - index, ledCount);
                    intensity = Math.Max(0.04, Math.Exp(-distance * 0.72));
                    break;
            }

            var scale = alpha * intensity;
            rendered[index] = Color.FromRgb(
                Scale(color.R, scale),
                Scale(color.G, scale),
                Scale(color.B, scale));
        }

        return rendered;
    }

    private static Color FromHsv(double hue)
    {
        var sector = PositiveModulo(hue, 1) * 6;
        var index = (int)Math.Floor(sector);
        var fraction = sector - index;
        const double saturation = 0.96;
        const double value = 1;
        var p = value * (1 - saturation);
        var q = value * (1 - fraction * saturation);
        var t = value * (1 - (1 - fraction) * saturation);

        var (red, green, blue) = index switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q)
        };
        return Color.FromRgb(ToByte(red), ToByte(green), ToByte(blue));
    }

    private static double PositiveModulo(double value, double divisor) =>
        ((value % divisor) + divisor) % divisor;

    private static byte Scale(byte channel, double scale) =>
        (byte)Math.Clamp(Math.Round(channel * scale), 0, 255);

    private static byte ToByte(double value) =>
        (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
