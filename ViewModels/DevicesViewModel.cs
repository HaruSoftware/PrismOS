using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using PrismOS.Models;
using PrismOS.Services;
using PrismOS.Commands;

namespace PrismOS.ViewModels;

public sealed class DevicesViewModel : INotifyPropertyChanged
{
    private string _searchText = string.Empty;
    private string _selectedFilter = "Todos";
    private readonly ILightingService _lightingService;
    private readonly RelayCommand _refreshCommand;
    private readonly RelayCommand _addDeviceCommand;
    private readonly RelayCommand _removeDeviceCommand;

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
        _removeDeviceCommand = new RelayCommand(parameter =>
        {
            if (parameter is LightingDevice device)
            {
                _lightingService.RemoveDevice(device);
                Refresh();
            }
        });

        Devices = new ObservableCollection<LightingDevice>(lightingService.GetDevices());
        DetectedDevices = new ObservableCollection<LightingDevice>(lightingService.GetDetectedDevices());
        SceneOptions = [];
        RefreshSceneOptions();
        VisibleDevices = CollectionViewSource.GetDefaultView(Devices);
        VisibleDevices.Filter = MatchesFilter;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LightingDevice> Devices { get; }

    public ObservableCollection<LightingDevice> DetectedDevices { get; }

    public ObservableCollection<LightingScene> SceneOptions { get; }

    public ICollectionView VisibleDevices { get; }

    public ICommand RefreshCommand => _refreshCommand;

    public ICommand AddDeviceCommand => _addDeviceCommand;

    public ICommand RemoveDeviceCommand => _removeDeviceCommand;

    public IReadOnlyList<string> Filters { get; } = ["Todos", "Conectados", "Desconectados"];

    public int TotalDeviceCount => Devices.Count;

    public int ActiveDeviceCount => Devices.Count(device => device.IsConnected);

    public int ZoneCount => Devices.Sum(device => device.ZoneCount);

    public void AssignScene(LightingDevice device, string sceneId)
    {
        _lightingService.AssignScene(device, sceneId);
        ReloadDevices();
    }

    public void Refresh()
    {
        _lightingService.Refresh();
        ReloadDevices();
    }

    private void ReloadDevices()
    {
        RefreshSceneOptions();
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
        VisibleDevices.Refresh();
        OnPropertyChanged(nameof(TotalDeviceCount));
        OnPropertyChanged(nameof(ActiveDeviceCount));
        OnPropertyChanged(nameof(ZoneCount));
    }

    private void RefreshSceneOptions()
    {
        var updatedOptions = new List<LightingScene>
        {
            new(string.Empty, "Sem cena", "Sem cena", "#000000", 0)
        };
        updatedOptions.AddRange(_lightingService.GetScenes());

        if (SceneOptions.Count == updatedOptions.Count &&
            SceneOptions.Select(option => option.Id).SequenceEqual(updatedOptions.Select(option => option.Id)))
        {
            for (var index = 0; index < updatedOptions.Count; index++)
            {
                if (SceneOptions[index] != updatedOptions[index])
                {
                    SceneOptions[index] = updatedOptions[index];
                }
            }
            return;
        }

        SceneOptions.Clear();
        foreach (var option in updatedOptions)
        {
            SceneOptions.Add(option);
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value)
            {
                return;
            }

            _searchText = value;
            OnPropertyChanged();
            VisibleDevices.Refresh();
        }
    }

    public string SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (_selectedFilter == value)
            {
                return;
            }

            _selectedFilter = value;
            OnPropertyChanged();
            VisibleDevices.Refresh();
        }
    }

    private bool MatchesFilter(object item)
    {
        if (item is not LightingDevice device)
        {
            return false;
        }

        var matchesStatus = _selectedFilter switch
        {
            "Conectados" => device.IsConnected,
            "Desconectados" => !device.IsConnected,
            _ => true
        };
        var matchesSearch = string.IsNullOrWhiteSpace(_searchText) ||
                            device.Name.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase) ||
                            device.Manufacturer.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase) ||
                            device.Zone.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase);

        return matchesStatus && matchesSearch;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
