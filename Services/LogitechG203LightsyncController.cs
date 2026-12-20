using System.Diagnostics;
using System.IO;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using HidSharp;
using HidSharp.Reports;
using PrismOS.Models;

namespace PrismOS.Services;

internal sealed class LogitechG203LightsyncController : IDisposable
{
    private const int LogitechVendorId = 0x046D;
    private const int G203LightsyncProductId = 0xC092;
    private const int G203LightsyncProductIdAlternate = 0xC09D;
    private const uint LogitechGamingUsagePage = 0xFF00;
    private const uint LightingUsage = 0x0002;
    private const string DeviceIdPrefix = "logitech:g203-lightsync:";
    private const int AnimationIntervalMilliseconds = 50;
    private const double G203BreathingPeriodScale = 2.8;

    private readonly object _sync = new();
    private readonly HidStream _deviceStream;
    private Timer? _animationTimer;
    private Stopwatch? _animationClock;
    private LightingSettings? _settings;
    private bool _acknowledgementTimeoutLogged;
    private bool _disposed;
    private int _animationVersion;

    private LogitechG203LightsyncController(HidTarget target)
    {
        DeviceId = target.DeviceId;
        _deviceStream = target.Device.Open();
        _deviceStream.ReadTimeout = 100;
        try
        {
            WriteLightingReport(BuildSoftwareControlReport());
        }
        catch
        {
            _deviceStream.Dispose();
            throw;
        }
    }

    public string DeviceId { get; }

    public static IReadOnlyList<LightingDevice> Detect()
    {
        try
        {
            return EnumerateTargets()
                .Select(target => new LightingDevice(
                    "Logitech G203 LIGHTSYNC",
                    "Logitech",
                    "RGB de zona única · efeitos do PrismOS",
                    true,
                    100,
                    target.DeviceId,
                    DeviceType: LightingDeviceType.Mouse))
                .ToArray();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceWarning($"Could not enumerate Logitech G203 LIGHTSYNC HID interfaces: {exception.Message}");
            return [];
        }
    }

    public static LogitechG203LightsyncController Connect(string deviceId)
    {
        var target = FindTarget(deviceId);
        return new LogitechG203LightsyncController(target);
    }

    public void ApplySettings(LightingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopAnimation();
            _settings = settings;

            if (UsesSoftwareAnimation(settings))
            {
                _animationClock = Stopwatch.StartNew();
                ApplyAnimatedFrame(0);
                var version = _animationVersion;
                _animationTimer = new Timer(
                    UpdateAnimatedFrame,
                    version,
                    AnimationIntervalMilliseconds,
                    AnimationIntervalMilliseconds);
                return;
            }

            WriteLightingReport(BuildHardwareLightingReport(settings));
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            StopAnimation();
            _disposed = true;
            _deviceStream.Dispose();
        }
    }

    private static HidTarget FindTarget(string deviceId)
    {
        var target = EnumerateTargets().FirstOrDefault(target =>
            target.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
        return target ?? throw new IOException("The Logitech G203 LIGHTSYNC is no longer connected.");
    }

    private static IEnumerable<HidTarget> EnumerateTargets()
    {
        var endpoints = DeviceList.Local.GetHidDevices(LogitechVendorId)
            .Where(device => IsSupportedProduct(device.ProductID))
            .Select(device => (Device: device, Usage: GetUsage(device)))
            .Where(endpoint => endpoint.Usage == LightingUsage)
            .GroupBy(endpoint => GetDevicePathKey(endpoint.Device.DevicePath), StringComparer.OrdinalIgnoreCase);

        foreach (var endpoint in endpoints.Select(group => group.First().Device))
        {
            var pathKey = GetDevicePathKey(endpoint.DevicePath);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pathKey)));
            yield return new HidTarget(
                $"{DeviceIdPrefix}{endpoint.ProductID:X4}:{hash}",
                endpoint);
        }
    }

    private static uint? GetUsage(HidDevice device)
    {
        try
        {
            var usage = device.GetReportDescriptor().DeviceItems
                .SelectMany(item => item.Usages.GetAllValues())
                .FirstOrDefault();
            return usage >> 16 == LogitechGamingUsagePage ? usage & 0xFFFF : null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            Trace.TraceWarning($"Could not read a Logitech G203 LIGHTSYNC HID descriptor: {exception.Message}");
            return null;
        }
    }

    private static bool IsSupportedProduct(int productId) =>
        productId is G203LightsyncProductId or G203LightsyncProductIdAlternate;

    private static string GetDevicePathKey(string path)
    {
        var collectionStart = path.IndexOf("&Col", StringComparison.OrdinalIgnoreCase);
        if (collectionStart < 0)
        {
            return path;
        }

        var collectionEnd = collectionStart + 4;
        while (collectionEnd < path.Length && Uri.IsHexDigit(path[collectionEnd]))
        {
            collectionEnd++;
        }

        var key = path.Remove(collectionStart, collectionEnd - collectionStart);
        var guidSeparator = key.LastIndexOf('#');
        if (guidSeparator < 0)
        {
            return key;
        }

        var instanceSeparator = key.LastIndexOf('&', guidSeparator);
        if (instanceSeparator >= 0)
        {
            key = key.Remove(instanceSeparator, guidSeparator - instanceSeparator);
        }

        return key;
    }

    private static bool UsesSoftwareAnimation(LightingSettings settings) =>
        settings.Effect is LightingEffect.Wave or LightingEffect.Pulse or LightingEffect.Comet ||
        settings.Effect == LightingEffect.Static && settings.ColorMode == LightingColorMode.FullColor;

    private void WriteLightingReport(byte[] report)
    {
        _deviceStream.Write(report);
        ReadResponse();
    }

    private void ReadResponse()
    {
        var response = new byte[_deviceStream.Device.GetMaxInputReportLength()];
        try
        {
            _deviceStream.Read(response);
        }
        catch (TimeoutException)
        {
            if (!_acknowledgementTimeoutLogged)
            {
                _acknowledgementTimeoutLogged = true;
                Trace.TraceWarning("The Logitech G203 LIGHTSYNC did not acknowledge a lighting report before timeout.");
            }
        }
    }

    private static byte[] BuildSoftwareControlReport()
    {
        var report = new byte[20];
        report[0] = 0x11;
        report[1] = 0xFF;
        report[2] = 0x0E;
        report[3] = 0x50;
        report[4] = 0x01;
        report[5] = 0x03;
        report[6] = 0x07;
        return report;
    }

    private static byte[] BuildHardwareLightingReport(LightingSettings settings)
    {
        var report = new byte[20];
        report[0] = 0x11;
        report[1] = 0xFF;
        report[2] = 0x0E;
        report[3] = 0x10;
        report[4] = 0x00;

        var alpha = (byte)Math.Clamp(settings.Alpha, 0, 100);
        var speed = GetDeviceSpeed(settings.PeriodMilliseconds);
        if (alpha == 0)
        {
            report[5] = 0x00;
        }
        else
        {
            switch (settings.Effect)
            {
                case LightingEffect.Off:
                    report[5] = 0x00;
                    break;
                case LightingEffect.Static:
                    report[5] = 0x01;
                    var color = LightingEffectRenderer.Render(settings, 1, 0)[0];
                    report[6] = color.R;
                    report[7] = color.G;
                    report[8] = color.B;
                    report[9] = 0x02;
                    break;
                case LightingEffect.Breathing:
                    var breathingSpeed = GetDeviceBreathingSpeed(settings.PeriodMilliseconds);
                    report[5] = 0x04;
                    report[6] = settings.Color.R;
                    report[7] = settings.Color.G;
                    report[8] = settings.Color.B;
                    report[9] = (byte)(breathingSpeed >> 8);
                    report[10] = (byte)breathingSpeed;
                    report[12] = alpha;
                    break;
                case LightingEffect.Rainbow:
                case LightingEffect.ColorCycle:
                    report[5] = 0x02;
                    report[11] = (byte)(speed >> 8);
                    report[12] = (byte)speed;
                    report[13] = alpha;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(settings),
                        settings.Effect,
                        "The Logitech G203 LIGHTSYNC effect has no hardware mapping.");
            }
        }

        report[16] = 0x01;
        return report;
    }

    private static byte[] BuildDirectColorReport(IReadOnlyList<System.Windows.Media.Color> colors)
    {
        var report = new byte[20];
        report[0] = 0x11;
        report[1] = 0xFF;
        report[2] = 0x12;
        report[3] = 0x10;
        for (var index = 0; index < 3; index++)
        {
            var offset = 4 + index * 4;
            report[offset] = (byte)(index + 1);
            report[offset + 1] = colors[index].R;
            report[offset + 2] = colors[index].G;
            report[offset + 3] = colors[index].B;
        }

        report[16] = 0xFF;
        return report;
    }

    private static ushort GetDeviceSpeed(int periodMilliseconds)
        => (ushort)Math.Clamp(periodMilliseconds, 1_000, 20_000);

    private static ushort GetDeviceBreathingSpeed(int periodMilliseconds)
    {
        var scaledPeriod = (int)Math.Round(
            Math.Clamp(periodMilliseconds, 100, 60_000) * G203BreathingPeriodScale);
        return (ushort)Math.Clamp(scaledPeriod, 1_000, 20_000);
    }

    private static byte[] BuildApplyReport() =>
    [
        0x11, 0xFF, 0x12, 0x70,
        0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00
    ];

    private void ApplyAnimatedFrame(double elapsedSeconds)
    {
        if (_settings is null)
        {
            return;
        }

        var colors = LightingEffectRenderer.Render(_settings, 3, elapsedSeconds);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            WriteLightingReport(BuildDirectColorReport(colors));
            WriteLightingReport(BuildApplyReport());
        }
    }

    private void UpdateAnimatedFrame(object? state)
    {
        if (state is not int version)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || version != _animationVersion || _animationClock is null)
            {
                return;
            }

            try
            {
                ApplyAnimatedFrame(_animationClock.Elapsed.TotalSeconds);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
            {
                Trace.TraceError($"Could not animate the Logitech G203 LIGHTSYNC: {exception.Message}");
                StopAnimation();
            }
        }
    }

    private void StopAnimation()
    {
        _animationVersion++;
        _animationTimer?.Dispose();
        _animationTimer = null;
        _animationClock = null;
    }

    private sealed record HidTarget(string DeviceId, HidDevice Device);
}
