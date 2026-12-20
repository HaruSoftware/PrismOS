using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using PrismOS.Models;
using PrismOS.Services;
using PrismOS.Commands;

namespace PrismOS.ViewModels;

public sealed class DevicesViewModel : INotifyPropertyChanged
{
    private readonly ILightingService _lightingService;
    private readonly RelayCommand _refreshCommand;
    private readonly RelayCommand _addDeviceCommand;

    public DevicesViewModel(ILightingService lightingService)
    {
        ArgumentNullException.ThrowIfNull(lightingService);
        _lightingService = lightingService;
        _refreshCommand = new RelayCommand(_ => Refresh());
        _addDeviceCommand = new RelayCommand(parameter =>
        {
            if (parameter is LightingDevice device)
            {
                _lightingService.AddDevice(device);
                Refresh();
            }
        });

        Devices = new ObservableCollection<LightingDevice>(lightingService.GetDevices());
        DetectedDevices = new ObservableCollection<LightingDevice>(lightingService.GetDetectedDevices());
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LightingDevice> Devices { get; }

    public ObservableCollection<LightingDevice> DetectedDevices { get; }

    public ICommand RefreshCommand => _refreshCommand;

    public ICommand AddDeviceCommand => _addDeviceCommand;

    public int TotalDeviceCount => Devices.Count;

    public int ActiveDeviceCount => Devices.Count(device => device.IsConnected);

    public int ComponentTypeCount => Devices.Select(device => device.DeviceType).Distinct().Count();

    public bool HasAdministratorIssue =>
        Devices.Concat(DetectedDevices).Any(device => device.RequiresAdministrator);

    public bool IsRamRgbControlAvailable => _lightingService.IsRamRgbControllerDetected;

    public bool IsXpgMemoryInstalled => _lightingService.IsXpgMemoryInstalled;

    public string RamRgbDetectionStatus => _lightingService.RamRgbDetectionStatus;

    public bool RamRgbControlEnabled
    {
        get => _lightingService.RamRgbControlEnabled;
        set
        {
            if (RamRgbControlEnabled == value)
            {
                return;
            }

            _lightingService.SetRamRgbControlEnabled(value);
            OnPropertyChanged();
        }
    }

    public void RemoveDevice(LightingDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _lightingService.RemoveDevice(device);
        Refresh();
    }

    public void Refresh()
    {
        _lightingService.Refresh();
        ReloadDevices();
    }

    private void ReloadDevices()
    {
        Devices.Clear();
        foreach (var device in _lightingService.GetDevices())
        {
            Devices.Add(device);
        }
        DetectedDevices.Clear();
        foreach (var device in _lightingService.GetDetectedDevices())
        {
            DetectedDevices.Add(device);
        }
        OnPropertyChanged(nameof(TotalDeviceCount));
        OnPropertyChanged(nameof(ActiveDeviceCount));
        OnPropertyChanged(nameof(ComponentTypeCount));
        OnPropertyChanged(nameof(HasAdministratorIssue));
        OnPropertyChanged(nameof(IsRamRgbControlAvailable));
        OnPropertyChanged(nameof(IsXpgMemoryInstalled));
        OnPropertyChanged(nameof(RamRgbDetectionStatus));
        OnPropertyChanged(nameof(RamRgbControlEnabled));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
