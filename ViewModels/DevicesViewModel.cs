using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using PrismOS.Models;
using PrismOS.Services;

namespace PrismOS.ViewModels;

public sealed class DevicesViewModel : INotifyPropertyChanged
{
    private string _searchText = string.Empty;
    private string _selectedFilter = "Todos";

    public DevicesViewModel(ILightingService lightingService)
    {
        ArgumentNullException.ThrowIfNull(lightingService);

        Devices = new ObservableCollection<LightingDevice>(lightingService.GetDevices());
        VisibleDevices = CollectionViewSource.GetDefaultView(Devices);
        VisibleDevices.Filter = MatchesFilter;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LightingDevice> Devices { get; }

    public ICollectionView VisibleDevices { get; }

    public IReadOnlyList<string> Filters { get; } = ["Todos", "Conectados", "Desconectados"];

    public int TotalDeviceCount => Devices.Count;

    public int ActiveDeviceCount => Devices.Count(device => device.IsConnected);

    public int ZoneCount => Devices.Select(device => device.Zone).Distinct().Count();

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
