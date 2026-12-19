using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;

namespace PrismOS.Services;

internal enum PolychromeZoneTarget
{
    Integrated,
    Addressable
}

internal sealed class AsrockPolychromeController : IDisposable
{
    private const byte DeviceAddress = 0x6A;
    private const byte FirmwareRegister = 0x00;
    private const byte ZoneConfigurationRegister = 0x33;
    private const byte StaticMode = 0x11;
    private const string SetupSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

    private readonly PawnIoSmbusBus _bus;
    private readonly Zone[] _zones;
    private readonly Zone[] _integratedZones;
    private readonly Zone[] _addressableZones;
    private readonly int _firmwareMajor;
    private readonly int _firmwareMinor;
    private readonly int _renderedLedCount;
    private bool _staticModeConfigured;
    private bool _disposed;

    private AsrockPolychromeController(PawnIoSmbusBus bus)
    {
        _bus = bus;
        var firmware = _bus.WithBusLock(current => current.ReadBlockLocked(DeviceAddress, FirmwareRegister));
        if (firmware.Length != 2)
        {
            throw new InvalidDataException($"A versão do firmware Polychrome retornou {firmware.Length} bytes; eram esperados 2.");
        }

        _firmwareMajor = firmware[0];
        _firmwareMinor = firmware[1];
        if (_firmwareMajor is not (2 or 3))
        {
            throw new NotSupportedException($"Firmware Polychrome {_firmwareMajor}.{_firmwareMinor} não é suportado.");
        }

        var zoneCounts = _bus.WithBusLock(current => current.ReadBlockLocked(DeviceAddress, ZoneConfigurationRegister));
        if (zoneCounts.Length != 6 || zoneCounts.Any(count => count > 100) || zoneCounts.All(count => count == 0))
        {
            throw new InvalidDataException("A configuração de zonas do controlador Polychrome é inválida.");
        }

        _zones = zoneCounts
            .Select((ledCount, index) => new Zone((byte)index, ledCount))
            .Where(zone => zone.LedCount > 0)
            .ToArray();
        _integratedZones = _zones.Where(zone => zone.Index != 5).ToArray();
        _addressableZones = _zones.Where(zone => zone.Index == 5).ToArray();

        _renderedLedCount = _firmwareMajor == 2
            ? _zones.Length
            : _zones.Sum(zone => zone.Index == 5 ? 1 : zone.LedCount);
        if (_renderedLedCount is < 1 or > 128)
        {
            throw new NotSupportedException("A quantidade de LEDs excede o limite seguro deste controlador.");
        }
    }

    public int ZoneCount => _zones.Length;
    public int RenderedLedCount => _renderedLedCount;
    public int IntegratedZoneCount => _zones.Count(zone => zone.Index != 5);
    public bool HasAddressableZone => _zones.Any(zone => zone.Index == 5);
    public int AddressableLedCount => _zones.FirstOrDefault(zone => zone.Index == 5)?.LedCount ?? 0;
    public bool SupportsHardwareBreathing => _firmwareMajor == 3;
    public bool SupportsHardwareWave => _firmwareMajor == 3;
    public bool SupportsHardwareRainbow => _firmwareMajor == 3;
    public bool SupportsHardwareColorCycle => _firmwareMajor == 3;
    public bool SupportsHardwareComet => _firmwareMajor == 3;
    public string FirmwareLabel => $"Polychrome V{_firmwareMajor - 1} · firmware {_firmwareMajor}.{_firmwareMinor}";
    public string ZoneLabel => $"{ZoneCount} zonas";

    public static AsrockPolychromeController Connect(string dependencyDirectory)
    {
        var modulePath = Path.Combine(dependencyDirectory, "SmbusPIIX4.bin");
        var setupPath = Path.Combine(dependencyDirectory, "PawnIO_setup.exe");

        PawnIoSmbusBus bus;
        try
        {
            bus = new PawnIoSmbusBus(modulePath);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is 2 or 3)
        {
            InstallPawnIo(setupPath);
            bus = new PawnIoSmbusBus(modulePath);
        }

        try
        {
            try
            {
                return new AsrockPolychromeController(bus);
            }
            catch (Win32Exception exception) when (exception.NativeErrorCode == 433)
            {
                bus.SelectPort(1);
                try
                {
                    return new AsrockPolychromeController(bus);
                }
                catch (Win32Exception portException) when (portException.NativeErrorCode == 433)
                {
                    throw new Win32Exception(
                        portException.NativeErrorCode,
                        "Nenhum controlador Polychrome respondeu nas portas SMBus primária e auxiliar.");
                }
            }
        }
        catch
        {
            bus.Dispose();
            throw;
        }
    }

    public int GetColorCount(PolychromeZoneTarget target)
    {
        var targetZones = GetTargetZones(target);
        if (_firmwareMajor == 2)
        {
            return targetZones.Length;
        }

        return target == PolychromeZoneTarget.Addressable
            ? targetZones.Length
            : targetZones.Sum(zone => zone.LedCount);
    }

    public void ApplyColors(
        Color[] colors,
        PolychromeZoneTarget target,
        bool reconfigureStaticMode = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(colors);
        if (colors.Length != GetColorCount(target))
        {
            throw new ArgumentException("A quantidade de cores não corresponde à zona selecionada.", nameof(colors));
        }

        _bus.WithBusLock(current =>
        {
            if (reconfigureStaticMode || !_staticModeConfigured)
            {
                ConfigureStaticMode(current);
                _staticModeConfigured = true;
            }

            if (_firmwareMajor == 2)
            {
                var targetZones = GetTargetZones(target);
                for (var index = 0; index < targetZones.Length; index++)
                {
                    current.WriteBlockLocked(DeviceAddress, 0x31, [targetZones[index].Index]);
                    Thread.Sleep(1);
                    WriteColor(current, 0x11, colors[index]);
                    Thread.Sleep(1);
                }
            }
            else
            {
                WritePolychromeV2Colors(current, colors, target);
            }
            return 0;
        });
    }

    public void ApplyHardwareBreathing(Color[] colors, byte speed, PolychromeZoneTarget target)
        => ApplyHardwareEffect(colors, 0x12, speed, target);

    public void ApplyHardwareWave(Color[] colors, byte speed, PolychromeZoneTarget target)
        => ApplyHardwareEffect(colors, 0x17, speed, target);

    public void ApplyHardwareRainbow(byte speed, PolychromeZoneTarget target)
        => ApplyHardwareEffect(null, 0x1E, speed, target);

    public void ApplyHardwareColorCycle(byte speed, PolychromeZoneTarget target)
        => ApplyHardwareEffect(null, 0x14, speed, target);

    public void ApplyHardwareComet(Color[] colors, byte speed, PolychromeZoneTarget target)
        => ApplyHardwareEffect(colors, 0x1B, speed, target);

    private void ApplyHardwareEffect(Color[]? colors, byte mode, byte speed, PolychromeZoneTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!SupportsHardwareBreathing)
        {
            throw new NotSupportedException("Os efeitos por hardware requerem firmware Polychrome V2.");
        }
        var (minimumSpeed, maximumSpeed) = mode switch
        {
            0x12 => ((byte)0x02, (byte)0x0A),
            0x17 => ((byte)0x01, (byte)0x06),
            0x14 => ((byte)0x0A, (byte)0xA0),
            0x1B => ((byte)0x02, (byte)0x20),
            0x1E => ((byte)0x02, (byte)0x12),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        if (mode is not (0x14 or 0x1E) && colors is null)
        {
            throw new ArgumentNullException(nameof(colors));
        }
        if (colors is not null && colors.Length != GetColorCount(target))
        {
            throw new ArgumentException("A quantidade de cores não corresponde à zona selecionada.", nameof(colors));
        }
        if (speed < minimumSpeed || speed > maximumSpeed)
        {
            throw new ArgumentOutOfRangeException(nameof(speed));
        }

        _bus.WithBusLock(current =>
        {
            _staticModeConfigured = false;
            current.WriteBlockLocked(DeviceAddress, 0x30, [mode]);
            Thread.Sleep(1);
            current.WriteBlockLocked(DeviceAddress, 0x32, [0]);
            Thread.Sleep(1);
            current.WriteBlockLocked(DeviceAddress, mode, [speed]);
            Thread.Sleep(1);
            if (colors is not null)
            {
                WritePolychromeV2Colors(current, colors, target);
            }
            return 0;
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _bus.Dispose();
    }

    private void ConfigureStaticMode(PawnIoSmbusBus bus)
    {
        if (_firmwareMajor == 2)
        {
            foreach (var zone in _zones)
            {
                bus.WriteBlockLocked(DeviceAddress, 0x32, [0]);
                bus.WriteBlockLocked(DeviceAddress, 0x31, [zone.Index]);
                bus.WriteBlockLocked(DeviceAddress, 0x30, [StaticMode]);
                Thread.Sleep(1);
            }
        }
        else
        {
            bus.WriteBlockLocked(DeviceAddress, 0x30, [StaticMode]);
            Thread.Sleep(1);
            bus.WriteBlockLocked(DeviceAddress, 0x32, [0]);
            Thread.Sleep(1);
        }
    }

    private static void WriteColor(PawnIoSmbusBus bus, byte register, Color color) =>
        bus.WriteBlockLocked(DeviceAddress, register, [color.R, color.G, color.B]);

    private Zone[] GetTargetZones(PolychromeZoneTarget target) =>
        target switch
        {
            PolychromeZoneTarget.Integrated => _integratedZones,
            PolychromeZoneTarget.Addressable => _addressableZones,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };

    private void WritePolychromeV2Colors(
        PawnIoSmbusBus bus,
        Color[] colors,
        PolychromeZoneTarget target)
    {
        var colorIndex = 0;
        var ledIndex = 0;
        foreach (var zone in GetTargetZones(target))
        {
            var zoneLedCount = zone.Index == 5 ? 1 : zone.LedCount;
            for (var zoneLed = 0; zoneLed < zoneLedCount; zoneLed++)
            {
                var selectedLed = zone.Index == 5 ? (byte)0x19 : (byte)ledIndex++;
                bus.WriteBlockLocked(DeviceAddress, 0x31, [selectedLed]);
                Thread.Sleep(1);
                WriteColor(bus, 0x34, colors[colorIndex]);
                Thread.Sleep(1);
                colorIndex++;
            }
        }
    }

    private static void InstallPawnIo(string setupPath)
    {
        if (!File.Exists(setupPath))
        {
            throw new FileNotFoundException("O instalador incluído do PawnIO não foi encontrado.", setupPath);
        }

        var installer = File.ReadAllBytes(setupPath);
        var hash = Convert.ToHexString(SHA256.HashData(installer));
        if (!hash.Equals(SetupSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("O instalador PawnIO não corresponde à versão oficial verificada.");
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = setupPath,
            UseShellExecute = true,
            Verb = "runas"
        }) ?? throw new InvalidOperationException("Não foi possível iniciar o instalador PawnIO.");

        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"O instalador PawnIO terminou com o código {process.ExitCode}.");
        }
    }

    private sealed record Zone(byte Index, int LedCount);
}

internal sealed class PawnIoSmbusBus : IDisposable
{
    private readonly PawnIoClient _client;
    private readonly Mutex _accessMutex;
    private readonly object _sync = new();
    private int _previousPort = -1;
    private bool _disposed;

    public PawnIoSmbusBus(string modulePath)
    {
        _client = new PawnIoClient(modulePath);
        _accessMutex = new Mutex(false, @"Global\Access_SMBUS.HTP.Method");
        try
        {
            WithBusLock(current =>
            {
                var identity = _client.Execute("ioctl_identity", [], 3);
                var controllerName = new string(Enumerable.Range(0, 5)
                    .Select(index => (char)((identity[0] >> (index * 8)) & 0xFF))
                    .ToArray());
                if (!controllerName.Equals("PIIX4", StringComparison.Ordinal) ||
                    (identity[2] & 0xFFFF) != 0x1022)
                {
                    throw new NotSupportedException("O controlador SMBus AMD PIIX4 não foi encontrado.");
                }

                var previousPort = _client.Execute("ioctl_piix4_port_sel", [0], 1)[0];
                if (previousPort > 4)
                {
                    throw new InvalidDataException("O módulo SMBus retornou uma porta inválida.");
                }
                _previousPort = (int)previousPort;
                return 0;
            });
        }
        catch
        {
            _client.Dispose();
            _accessMutex.Dispose();
            throw;
        }
    }

    public T WithBusLock<T>(Func<PawnIoSmbusBus, T> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync)
        {
            try
            {
                if (!_accessMutex.WaitOne(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("O barramento SMBus está ocupado por outro processo.");
                }
            }
            catch (AbandonedMutexException)
            {
            }

            try
            {
                return operation(this);
            }
            finally
            {
                _accessMutex.ReleaseMutex();
            }
        }
    }

    public void SelectPort(int port)
    {
        if (port is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }

        WithBusLock(current =>
        {
            current._client.Execute("ioctl_piix4_port_sel", [(ulong)port], 1);
            return 0;
        });
    }

    public byte[] ReadBlockLocked(byte address, byte register)
    {
        var result = _client.Execute("ioctl_smbus_xfer", [address, 1, register, 5], 5);
        var length = (int)(result[0] & 0xFF);
        if (length > 32)
        {
            throw new InvalidDataException("O controlador SMBus retornou um bloco maior que o limite permitido.");
        }

        var data = new byte[length];
        for (var index = 0; index < length; index++)
        {
            var packedByteIndex = index + 1;
            data[index] = (byte)(result[packedByteIndex / sizeof(ulong)] >>
                                 ((packedByteIndex % sizeof(ulong)) * 8));
        }
        return data;
    }

    public void WriteBlockLocked(byte address, byte register, ReadOnlySpan<byte> data)
    {
        if (data.Length > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "SMBus blocks cannot exceed 32 data bytes.");
        }

        var input = new ulong[9];
        input[0] = address;
        input[1] = 0;
        input[2] = register;
        input[3] = 5;
        input[4] = (ulong)data.Length;
        for (var index = 0; index < data.Length; index++)
        {
            var byteIndex = index + 1;
            input[4 + byteIndex / sizeof(ulong)] |= (ulong)data[index] << ((byteIndex % sizeof(ulong)) * 8);
        }
        _client.Execute("ioctl_smbus_xfer", input, 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (_previousPort >= 0)
            {
                WithBusLock(current =>
                {
                    _client.Execute("ioctl_piix4_port_sel", [(ulong)_previousPort], 1);
                    return 0;
                });
            }
        }
        finally
        {
            _disposed = true;
            _client.Dispose();
            _accessMutex.Dispose();
        }
    }
}
