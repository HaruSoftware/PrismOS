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
    private double _brightness = 78;
    private LightingColorOption _selectedColor;

    public LightingViewModel(ILightingService lightingService)
    {
        ArgumentNullException.ThrowIfNull(lightingService);

        Devices = new ObservableCollection<LightingDevice>(lightingService.GetDevices());
        ColorOptions =
        [
            new(Color.FromRgb(0x9B, 0x7B, 0xFF), isSelected: true),
            new(Color.FromRgb(0x54, 0xC8, 0xFF)),
            new(Color.FromRgb(0x52, 0xD6, 0xA0)),
            new(Color.FromRgb(0xFF, 0xB4, 0x5F)),
            new(Color.FromRgb(0xFF, 0x6F, 0x91))
        ];
        _selectedColor = ColorOptions[0];
        SelectColorCommand = new RelayCommand(SelectColor);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LightingDevice> Devices { get; }

    public ObservableCollection<LightingColorOption> ColorOptions { get; }

    public ICommand SelectColorCommand { get; }

    public int ActiveDeviceCount => Devices.Count;

    public double Brightness
    {
        get => _brightness;
        set
        {
            var valueWithinRange = Math.Clamp(value, 0, 100);
            if (Math.Abs(_brightness - valueWithinRange) < double.Epsilon)
            {
                return;
            }

            _brightness = valueWithinRange;
            OnPropertyChanged();
        }
    }

    public Brush GlowBrush
    {
        get
        {
            var color = _selectedColor.Color;
            return new RadialGradientBrush
            {
                GradientStops = new GradientStopCollection
                {
                    new(color, 0),
                    new(Color.FromRgb(
                        (byte)(color.R * 0.45),
                        (byte)(color.G * 0.45),
                        (byte)(color.B * 0.45)), 0.55),
                    new(Color.FromRgb(23, 34, 49), 1)
                }
            };
        }
    }

    private void SelectColor(object? parameter)
    {
        if (parameter is not LightingColorOption selectedColor ||
            !ColorOptions.Contains(selectedColor) ||
            ReferenceEquals(selectedColor, _selectedColor))
        {
            return;
        }

        _selectedColor.IsSelected = false;
        _selectedColor = selectedColor;
        _selectedColor.IsSelected = true;
        OnPropertyChanged(nameof(GlowBrush));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
