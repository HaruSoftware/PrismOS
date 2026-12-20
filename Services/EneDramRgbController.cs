using System.ComponentModel;
using System.Text;
using System.Windows.Media;
using PrismOS.Models;

namespace PrismOS.Services;

internal sealed class EneDramRgbController
{
    private const byte PointerCommand = 0x00;
    private const byte ReadDataCommand = 0x81;
    private const byte WriteDataCommand = 0x01;
    private const byte WriteBlockCommand = 0x03;
    private const byte ApplyValue = 0x01;

    private static readonly byte[] CandidateAddresses =
        [0x77, 0x76, 0x75, 0x74, 0x73, 0x72, 0x71, 0x70, 0x4F, 0x66, 0x67,
            0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40];

    private readonly PawnIoSmbusBus _bus;
    private readonly RamModuleController[] _controllers;

    private EneDramRgbController(PawnIoSmbusBus bus, RamModuleController[] controllers)
    {
        _bus = bus;
        _controllers = controllers;
    }

    public int ControllerCount => _controllers.Length;

    public int LedCount => _controllers.Max(controller => controller.LedCount);

    public string FirmwareLabel => string.Join(", ",
        _controllers.Select(controller => controller.FirmwareName).Distinct(StringComparer.Ordinal));

    public static EneDramRgbDetection Detect(PawnIoSmbusBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        var (controllers, unsupportedFirmware) = bus.WithBusLock(current =>
        {
            var found = new List<RamModuleController>();
            var unsupported = new List<string>();
            var originalPort = current.SelectedPortLocked;
            try
            {
                foreach (var port in new[] { 0, 1 })
                {
                    current.SelectPortLocked(port);
                    foreach (var address in CandidateAddresses)
                    {
                        if (!HasEneSignature(current, address))
                        {
                            continue;
                        }

                        var firmwareName = ReadFirmwareName(current, address);
                        var map = GetSupportedMap(firmwareName);
                        if (map is null)
                        {
                            unsupported.Add(
                                $"{(string.IsNullOrEmpty(firmwareName) ? "firmware desconhecido" : firmwareName)} " +
                                $"(canal {port}, endereço 0x{address:X2})");
                            continue;
                        }

                        var ledCount = ReadRegister(current, address, 0x1C02);
                        if (ledCount is 0 || ledCount > map.MaximumLedCount)
                        {
                            unsupported.Add(
                                $"{firmwareName} com contagem de LEDs inválida ({ledCount}) " +
                                $"(canal {port}, endereço 0x{address:X2})");
                            continue;
                        }

                        found.Add(new RamModuleController(port, address, firmwareName, ledCount, map));
                    }
                }
            }
            finally
            {
                current.SelectPortLocked(originalPort);
            }

            return (found.ToArray(), unsupported.ToArray());
        });

        if (controllers.Length > 0)
        {
            return new EneDramRgbDetection(new EneDramRgbController(bus, controllers), string.Empty);
        }

        var status = unsupportedFirmware.Length > 0
            ? $"Foi encontrada uma assinatura ENE, mas o firmware ainda não é suportado: {string.Join("; ", unsupportedFirmware)}."
            : "Nenhuma assinatura de controlador ENE foi encontrada nos endereços RGB verificados dos canais SMBus 0 e 1.";
        return new EneDramRgbDetection(null, status);
    }

    public void ApplySettings(LightingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _bus.WithBusLock(current =>
        {
            var originalPort = current.SelectedPortLocked;
            try
            {
                foreach (var controller in _controllers)
                {
                    current.SelectPortLocked(controller.Port);
                    ApplySettings(current, controller, settings);
                }
            }
            finally
            {
                current.SelectPortLocked(originalPort);
            }

            return 0;
        });
    }

    private static bool HasEneSignature(PawnIoSmbusBus bus, byte address)
    {
        try
        {
            for (var index = 0; index < 16; index++)
            {
                if (bus.ReadByteDataLocked(address, (byte)(0xA0 + index)) != index)
                {
                    return false;
                }
            }
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 433)
        {
            return false;
        }

        return true;
    }

    private static string ReadFirmwareName(PawnIoSmbusBus bus, byte address)
    {
        var name = new StringBuilder(16);
        for (var index = 0; index < 16; index++)
        {
            var value = ReadRegister(bus, address, (ushort)(0x1000 + index));
            if (value == 0)
            {
                break;
            }

            if (value is < 0x20 or > 0x7E)
            {
                return string.Empty;
            }

            name.Append((char)value);
        }

        return name.ToString();
    }

    private static byte ReadRegister(PawnIoSmbusBus bus, byte address, ushort register)
    {
        bus.WriteWordDataLocked(address, PointerCommand, ReverseBytes(register));
        Thread.Sleep(1);
        return bus.ReadByteDataLocked(address, ReadDataCommand);
    }

    private static void ApplySettings(
        PawnIoSmbusBus bus,
        RamModuleController controller,
        LightingSettings settings)
    {
        var effect = GetEffect(settings.Effect);
        var colors = effect.UsesColorTable
            ? LightingEffectRenderer.Render(
                settings.Effect is LightingEffect.Static or LightingEffect.Off
                    ? settings
                    : settings with { Effect = LightingEffect.Static, ColorMode = LightingColorMode.Fixed },
                controller.LedCount,
                0)
            : [];

        WriteRegister(bus, controller, controller.Map.DirectRegister, 0);
        if (effect.UsesColorTable)
        {
            for (var led = 0; led < colors.Length; led++)
            {
                WriteColor(bus, controller, led, colors[led]);
            }
        }

        WriteRegister(bus, controller, controller.Map.ApplyRegister, ApplyValue);
        WriteRegister(bus, controller, controller.Map.ModeRegister, effect.Mode);
        WriteRegister(bus, controller, controller.Map.SpeedRegister, GetSpeed(settings.PeriodMilliseconds));
        WriteRegister(bus, controller, controller.Map.DirectionRegister, 0);
        WriteRegister(bus, controller, controller.Map.ApplyRegister, ApplyValue);
    }

    private static void WriteColor(
        PawnIoSmbusBus bus,
        RamModuleController controller,
        int led,
        Color color)
    {
        var register = (ushort)(controller.Map.ColorRegister + led * 3);
        if (led >= controller.LedCount ||
            register + 3 > controller.Map.ColorRegister + controller.Map.MaximumLedCount * 3)
        {
            throw new InvalidOperationException("A cor excede a tabela RGB validada para a memória.");
        }

        bus.WriteWordDataLocked(controller.Address, PointerCommand, ReverseBytes(register));
        Thread.Sleep(1);
        bus.WriteBlockLocked(controller.Address, WriteBlockCommand, [color.R, color.B, color.G]);
        Thread.Sleep(1);
    }

    private static void WriteRegister(
        PawnIoSmbusBus bus,
        RamModuleController controller,
        ushort register,
        byte value)
    {
        var map = controller.Map;
        var isApply = register == map.ApplyRegister && value == ApplyValue;
        var isDirectMode = register == map.DirectRegister && value == 0;
        var isSupportedMode = register == map.ModeRegister && value is 1 or 2 or 4 or 5 or 9 or 11;
        var isSpeed = register == map.SpeedRegister && value <= 4;
        var isDirection = register == map.DirectionRegister && value == 0;
        if (!isApply && !isDirectMode && !isSupportedMode && !isSpeed && !isDirection)
        {
            throw new InvalidOperationException($"O registrador ENE 0x{register:X4} não está autorizado.");
        }

        bus.WriteWordDataLocked(controller.Address, PointerCommand, ReverseBytes(register));
        Thread.Sleep(1);
        bus.WriteByteDataLocked(controller.Address, WriteDataCommand, value);
        Thread.Sleep(1);
    }

    private static EffectConfiguration GetEffect(LightingEffect effect) =>
        effect switch
        {
            LightingEffect.Breathing => new(2, true),
            LightingEffect.Wave => new(11, true),
            LightingEffect.Rainbow => new(5, false),
            LightingEffect.Pulse => new(2, true),
            LightingEffect.ColorCycle => new(4, false),
            LightingEffect.Comet => new(9, true),
            LightingEffect.Off => new(1, true),
            _ => new(1, true)
        };

    private static byte GetSpeed(int periodMilliseconds)
    {
        const int minimumPeriodMilliseconds = 100;
        const int maximumPeriodMilliseconds = 10_000;
        var normalizedPeriod = (Math.Clamp(periodMilliseconds, minimumPeriodMilliseconds, maximumPeriodMilliseconds) -
                                minimumPeriodMilliseconds) /
                               (double)(maximumPeriodMilliseconds - minimumPeriodMilliseconds);
        return (byte)Math.Round(normalizedPeriod * 4);
    }

    private static ushort ReverseBytes(ushort value) =>
        (ushort)((value << 8) | (value >> 8));

    private static ControllerMap? GetSupportedMap(string firmwareName) =>
        firmwareName switch
        {
            "DIMM_LED-0102" or "DIMM_LED-0103" => new(0x8010, 5, 0x8020, 0x8021, 0x8022, 0x8023, 0x80A0),
            "AUDA0-E6K5-0101" => new(0x8160, 10, 0x8020, 0x8021, 0x8022, 0x8023, 0x80A0),
            _ => null
        };

    private sealed record ControllerMap(
        ushort ColorRegister,
        byte MaximumLedCount,
        ushort DirectRegister,
        ushort ModeRegister,
        ushort SpeedRegister,
        ushort DirectionRegister,
        ushort ApplyRegister);

    private sealed record RamModuleController(
        int Port,
        byte Address,
        string FirmwareName,
        byte LedCount,
        ControllerMap Map);

    private readonly record struct EffectConfiguration(byte Mode, bool UsesColorTable);
}

internal sealed record EneDramRgbDetection(EneDramRgbController? Controller, string Status);
