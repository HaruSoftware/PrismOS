using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using PrismOS.Commands;
using PrismOS.Models;
using PrismOS.Services;

namespace PrismOS.ViewModels;

public sealed class LightingViewModel : INotifyPropertyChanged
{
    private readonly ILightingService _lightingService;
    private LightingSettings _appliedSettings;
    private Color _color;
    private int _alpha;
    private LightingEffect _effect;
    private LightingColorMode _colorMode;
    private double _periodSeconds;

    public LightingViewModel(ILightingService lightingService)
    {
        ArgumentNullException.ThrowIfNull(lightingService);
        _lightingService = lightingService;
        var settings = lightingService.GetLightingSettings();
        _appliedSettings = settings;
        _color = settings.Color;
        _alpha = settings.Alpha;
        _effect = settings.Effect;
        _colorMode = settings.ColorMode;
        _periodSeconds = settings.PeriodMilliseconds / 1000d;

        Devices = new ObservableCollection<LightingDevice>();
        DeviceSummaries = new ObservableCollection<LightingDeviceSummary>();
        ColorOptions =
        [
            new(Color.FromRgb(0xFF, 0x00, 0x00)),
            new(Color.FromRgb(0x00, 0xFF, 0x00)),
            new(Color.FromRgb(0x00, 0x00, 0xFF)),
            new(Color.FromRgb(0xD8, 0xE8, 0xFF)),
            new(Color.FromRgb(0x54, 0xA8, 0xFF)),
            new(Color.FromRgb(0x52, 0xD6, 0xA0)),
            new(Color.FromRgb(0xFF, 0xB4, 0x5F)),
            new(Color.FromRgb(0xFF, 0x6F, 0x91)),
            new(Color.FromRgb(0x9B, 0x7B, 0xFF))
        ];
        EffectOptions =
        [
            new(LightingEffect.Static, "Estática"),
            new(LightingEffect.Breathing, "Respiração"),
            new(LightingEffect.Wave, "Onda"),
            new(LightingEffect.Rainbow, "Arco-íris"),
            new(LightingEffect.Pulse, "Pulsar"),
            new(LightingEffect.ColorCycle, "Ciclo de cores"),
            new(LightingEffect.Comet, "Cometa"),
            new(LightingEffect.Off, "Tudo apagado")
        ];
        ColorModeOptions =
        [
            new(LightingColorMode.Fixed, "Cor fixa"),
            new(LightingColorMode.FullColor, "Totalmente colorido")
        ];
        SelectColorCommand = new RelayCommand(SelectColor);
        ApplyLightingCommand = new RelayCommand(_ => ApplyLighting());
        UpdateSelectedColor();
        ReloadDataFromService();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LightingDevice> Devices { get; }

    public ObservableCollection<LightingDeviceSummary> DeviceSummaries { get; }

    public ObservableCollection<LightingColorOption> ColorOptions { get; }

    public IReadOnlyList<LightingEffectChoice> EffectOptions { get; }

    public IReadOnlyList<LightingColorModeChoice> ColorModeOptions { get; }

    public ICommand SelectColorCommand { get; }

    public ICommand ApplyLightingCommand { get; }

    public int TotalDeviceCount => Devices.Count;

    public int ConnectedDeviceCount => Devices.Count(device => device.IsConnected);

    public int AppliedDeviceCount => ConnectedDeviceCount;

    public string AppliedEffectName => _appliedSettings.EffectName;

    public string AppliedColorHex => _appliedSettings.Effect == LightingEffect.Off
        ? "Apagado"
        : $"#{_appliedSettings.Color.R:X2}{_appliedSettings.Color.G:X2}{_appliedSettings.Color.B:X2}";

    public LightingEffect Effect
    {
        get => _effect;
        set
        {
            if (_effect == value)
            {
                return;
            }

            _effect = value;
            OnPropertyChanged();
            if (IsAlwaysFullColorEffect(value) && _colorMode != LightingColorMode.FullColor)
            {
                _colorMode = LightingColorMode.FullColor;
                OnPropertyChanged(nameof(ColorMode));
            }
            else if (value != LightingEffect.Static && _colorMode != LightingColorMode.Fixed)
            {
                _colorMode = LightingColorMode.Fixed;
                OnPropertyChanged(nameof(ColorMode));
            }
            OnPropertyChanged(nameof(CanChooseColorMode));
            OnPropertyChanged(nameof(IsColorEditable));
            OnPropertyChanged(nameof(IsEffectTimingEnabled));
            OnPropertyChanged(nameof(ColorStatus));
            OnPropertyChanged(nameof(ShowColorStatus));
        }
    }

    public Color Color
    {
        get => _color;
        set
        {
            if (_color == value)
            {
                return;
            }

            _color = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ColorBrush));
            OnPropertyChanged(nameof(ColorHex));
            UpdateSelectedColor();
        }
    }

    public Brush ColorBrush => new SolidColorBrush(Color);

    public string ColorHex => $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";

    public int Alpha
    {
        get => _alpha;
        set
        {
            var boundedValue = Math.Clamp(value, 0, 100);
            if (_alpha == boundedValue)
            {
                return;
            }

            _alpha = boundedValue;
            OnPropertyChanged();
        }
    }

    public LightingColorMode ColorMode
    {
        get => _colorMode;
        set
        {
            if (_colorMode == value)
            {
                return;
            }

            _colorMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsColorEditable));
            OnPropertyChanged(nameof(ColorStatus));
            OnPropertyChanged(nameof(ShowColorStatus));
        }
    }

    public bool CanChooseColorMode => Effect == LightingEffect.Static;

    public bool IsColorEditable =>
        Effect != LightingEffect.Off &&
        !IsAlwaysFullColorEffect(Effect) &&
        (Effect != LightingEffect.Static || ColorMode == LightingColorMode.Fixed);

    public bool IsEffectTimingEnabled => Effect != LightingEffect.Off;

    public string ColorStatus => Effect switch
    {
        LightingEffect.Off =>
            "Este efeito desliga todos os LEDs; cor, período e intensidade não se aplicam.",
        LightingEffect.Rainbow or LightingEffect.ColorCycle =>
            "Este efeito usa o espectro de cores automaticamente.",
        _ when Effect != LightingEffect.Static =>
            "Este efeito usa uma cor fixa; use Estática para exibir várias cores.",
        _ when ColorMode == LightingColorMode.FullColor =>
            "A cor fixa fica desativada no modo totalmente colorido.",
        _ => string.Empty
    };

    public bool ShowColorStatus => !string.IsNullOrEmpty(ColorStatus);

    public double PeriodSeconds
    {
        get => _periodSeconds;
        set
        {
            var boundedValue = Math.Clamp(value, 0.1, 10);
            if (Math.Abs(_periodSeconds - boundedValue) < 0.001)
            {
                return;
            }

            _periodSeconds = boundedValue;
            OnPropertyChanged();
        }
    }

    public void RefreshData()
    {
        _lightingService.Refresh();
        ReloadDataFromService();
    }

    private void SelectColor(object? parameter)
    {
        if (parameter is LightingColorOption option && ColorOptions.Contains(option))
        {
            Color = option.Color;
        }
    }

    private void ApplyLighting()
    {
        var settings = new LightingSettings(
            ColorHex,
            Alpha,
            Effect,
            (int)Math.Round(PeriodSeconds * 1000),
            ColorMode);
        _lightingService.ApplyLightingSettings(settings);
        _appliedSettings = _lightingService.GetLightingSettings();
        OnPropertyChanged(nameof(AppliedEffectName));
        OnPropertyChanged(nameof(AppliedColorHex));
        ReloadDataFromService();
    }

    private void ReloadDataFromService()
    {
        Devices.Clear();
        foreach (var device in _lightingService.GetDevices())
        {
            Devices.Add(device);
        }

        DeviceSummaries.Clear();
        foreach (var device in Devices)
        {
            DeviceSummaries.Add(new LightingDeviceSummary(
                device.Name,
                device.Manufacturer,
                _appliedSettings.EffectName,
                device.ConnectionLabel,
                device.IsConnected));
        }

        OnPropertyChanged(nameof(TotalDeviceCount));
        OnPropertyChanged(nameof(ConnectedDeviceCount));
        OnPropertyChanged(nameof(AppliedDeviceCount));
    }

    private void UpdateSelectedColor()
    {
        foreach (var option in ColorOptions)
        {
            option.IsSelected = option.Color == Color;
        }
    }

    private static bool IsAlwaysFullColorEffect(LightingEffect effect) =>
        effect is LightingEffect.Rainbow or LightingEffect.ColorCycle;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
