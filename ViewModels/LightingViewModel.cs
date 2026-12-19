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
    private LightingScene? _selectedScene;
    private string _sceneName = string.Empty;
    private string _sceneDescription = string.Empty;
    private Color _sceneColor = Colors.White;
    private int _sceneAlpha = 100;
    private LightingEffect _sceneEffect;
    private LightingColorMode _sceneColorMode;
    private double _scenePeriodSeconds = 1;

    public LightingViewModel(ILightingService lightingService)
    {
        ArgumentNullException.ThrowIfNull(lightingService);
        _lightingService = lightingService;

        Devices = new ObservableCollection<LightingDevice>();
        DeviceSummaries = new ObservableCollection<LightingDeviceSummary>();
        Scenes = new ObservableCollection<LightingScene>(lightingService.GetScenes());
        SceneColorOptions =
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
            new(LightingEffect.Comet, "Cometa")
        ];
        ColorModeOptions =
        [
            new(LightingColorMode.Fixed, "Cor fixa"),
            new(LightingColorMode.FullColor, "Totalmente colorido")
        ];

        SelectSceneCommand = new RelayCommand(SelectScene);
        SelectSceneColorCommand = new RelayCommand(SelectSceneColor);
        SaveSceneCommand = new RelayCommand(_ => SaveScene());
        ApplySceneToAllCommand = new RelayCommand(_ => ApplySceneToAll());
        RefreshData();
        SelectedScene = Scenes.FirstOrDefault();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LightingDevice> Devices { get; }

    public ObservableCollection<LightingDeviceSummary> DeviceSummaries { get; }

    public ObservableCollection<LightingScene> Scenes { get; }

    public ObservableCollection<LightingColorOption> SceneColorOptions { get; }

    public IReadOnlyList<LightingEffectChoice> EffectOptions { get; }

    public IReadOnlyList<LightingColorModeChoice> ColorModeOptions { get; }

    public ICommand SelectSceneCommand { get; }

    public ICommand SelectSceneColorCommand { get; }

    public ICommand SaveSceneCommand { get; }

    public ICommand ApplySceneToAllCommand { get; }

    public LightingScene? SelectedScene
    {
        get => _selectedScene;
        set
        {
            if (ReferenceEquals(_selectedScene, value))
            {
                return;
            }

            _selectedScene = value;
            OnPropertyChanged();
            LoadSelectedScene();
        }
    }

    public string SceneName
    {
        get => _sceneName;
        set
        {
            if (_sceneName == value)
            {
                return;
            }

            _sceneName = value;
            OnPropertyChanged();
        }
    }

    public string SceneDescription
    {
        get => _sceneDescription;
        set
        {
            if (_sceneDescription == value)
            {
                return;
            }

            _sceneDescription = value;
            OnPropertyChanged();
        }
    }

    public Color SceneColor
    {
        get => _sceneColor;
        set
        {
            if (_sceneColor == value)
            {
                return;
            }

            _sceneColor = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SceneColorBrush));
            OnPropertyChanged(nameof(SceneColorHex));
            UpdateSelectedColor();
        }
    }

    public Brush SceneColorBrush => new SolidColorBrush(SceneColor);

    public string SceneColorHex => $"#{SceneColor.R:X2}{SceneColor.G:X2}{SceneColor.B:X2}";

    public int SceneAlpha
    {
        get => _sceneAlpha;
        set
        {
            var boundedValue = Math.Clamp(value, 0, 100);
            if (_sceneAlpha == boundedValue)
            {
                return;
            }

            _sceneAlpha = boundedValue;
            OnPropertyChanged();
        }
    }

    public LightingEffect SceneEffect
    {
        get => _sceneEffect;
        set
        {
            if (_sceneEffect == value)
            {
                return;
            }

            _sceneEffect = value;
            OnPropertyChanged();
            if (IsAlwaysFullColorEffect(value) && _sceneColorMode != LightingColorMode.FullColor)
            {
                _sceneColorMode = LightingColorMode.FullColor;
                OnPropertyChanged(nameof(SceneColorMode));
            }
            else if (value != LightingEffect.Static && _sceneColorMode != LightingColorMode.Fixed)
            {
                _sceneColorMode = LightingColorMode.Fixed;
                OnPropertyChanged(nameof(SceneColorMode));
            }
            OnPropertyChanged(nameof(CanChooseSceneColorMode));
            OnPropertyChanged(nameof(IsSceneColorEditable));
            OnPropertyChanged(nameof(SceneColorStatus));
            OnPropertyChanged(nameof(ShowSceneColorStatus));
        }
    }

    public LightingColorMode SceneColorMode
    {
        get => _sceneColorMode;
        set
        {
            if (_sceneColorMode == value)
            {
                return;
            }

            _sceneColorMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSceneColorEditable));
            OnPropertyChanged(nameof(SceneColorStatus));
            OnPropertyChanged(nameof(ShowSceneColorStatus));
        }
    }

    public bool CanChooseSceneColorMode => SceneEffect == LightingEffect.Static;

    public bool IsSceneColorEditable =>
        !IsAlwaysFullColorEffect(SceneEffect) &&
        (SceneEffect != LightingEffect.Static || SceneColorMode == LightingColorMode.Fixed);

    public string SceneColorStatus => SceneEffect switch
    {
        LightingEffect.Rainbow or LightingEffect.ColorCycle =>
            "Este efeito usa o espectro de cores automaticamente.",
        _ when SceneEffect != LightingEffect.Static =>
            "Este efeito usa uma cor fixa; use Estática para exibir várias cores.",
        _ when SceneColorMode == LightingColorMode.FullColor =>
            "A cor fixa fica desativada no modo totalmente colorido.",
        _ => string.Empty
    };

    public bool ShowSceneColorStatus => !string.IsNullOrEmpty(SceneColorStatus);

    public double ScenePeriodSeconds
    {
        get => _scenePeriodSeconds;
        set
        {
            var boundedValue = Math.Clamp(value, 0.1, 60);
            if (Math.Abs(_scenePeriodSeconds - boundedValue) < 0.001)
            {
                return;
            }

            _scenePeriodSeconds = boundedValue;
            OnPropertyChanged();
        }
    }

    public int TotalDeviceCount => Devices.Count;

    public int ConnectedDeviceCount => Devices.Count(device => device.IsConnected);

    public int AssignedDeviceCount => Devices.Count(device => !string.IsNullOrWhiteSpace(device.SceneId));

    public int SceneCount => Scenes.Count;

    public void RefreshData()
    {
        _lightingService.Refresh();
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
            var sceneName = Scenes.FirstOrDefault(scene => scene.Id == device.SceneId)?.Name ?? "Sem cena";
            DeviceSummaries.Add(new LightingDeviceSummary(
                device.Name,
                device.Manufacturer,
                device.ConnectionLabel,
                sceneName,
                device.IsConnected));
        }

        OnPropertyChanged(nameof(TotalDeviceCount));
        OnPropertyChanged(nameof(ConnectedDeviceCount));
        OnPropertyChanged(nameof(AssignedDeviceCount));
    }

    private void SelectScene(object? parameter)
    {
        if (parameter is LightingScene scene)
        {
            SelectedScene = Scenes.FirstOrDefault(item => item.Id == scene.Id);
        }
    }

    private void SelectSceneColor(object? parameter)
    {
        if (parameter is LightingColorOption option && SceneColorOptions.Contains(option))
        {
            SceneColor = option.Color;
        }
    }

    private void LoadSelectedScene()
    {
        if (_selectedScene is null)
        {
            return;
        }

        SceneName = _selectedScene.Name;
        SceneDescription = _selectedScene.Description;
        SceneColor = _selectedScene.Color;
        SceneAlpha = _selectedScene.Alpha;
        SceneColorMode = _selectedScene.ColorMode;
        SceneEffect = _selectedScene.Effect;
        ScenePeriodSeconds = _selectedScene.PeriodMilliseconds / 1000d;
    }

    private void SaveScene()
    {
        if (SelectedScene is null || string.IsNullOrWhiteSpace(SceneName))
        {
            return;
        }

        var updatedScene = SelectedScene with
        {
            Name = SceneName.Trim(),
            Description = SceneDescription.Trim(),
            ColorHex = $"#{SceneColor.R:X2}{SceneColor.G:X2}{SceneColor.B:X2}",
            Alpha = SceneAlpha,
            Effect = SceneEffect,
            PeriodMilliseconds = (int)Math.Round(ScenePeriodSeconds * 1000),
            ColorMode = SceneColorMode
        };
        _lightingService.SaveScene(updatedScene);
        RefreshScenes();
        SelectedScene = Scenes.First(scene => scene.Id == updatedScene.Id);
        ReloadDataFromService();
    }

    private void ApplySceneToAll()
    {
        if (SelectedScene is null)
        {
            return;
        }

        SaveScene();
        _lightingService.ApplySceneToAll(SelectedScene.Id);
        ReloadDataFromService();
    }

    private void RefreshScenes()
    {
        var selectedId = SelectedScene?.Id;
        Scenes.Clear();
        foreach (var scene in _lightingService.GetScenes())
        {
            Scenes.Add(scene);
        }

        OnPropertyChanged(nameof(SceneCount));
        if (selectedId is not null)
        {
            _selectedScene = Scenes.FirstOrDefault(scene => scene.Id == selectedId);
            OnPropertyChanged(nameof(SelectedScene));
        }
    }

    private void UpdateSelectedColor()
    {
        foreach (var option in SceneColorOptions)
        {
            option.IsSelected = option.Color == SceneColor;
        }
    }

    private static bool IsAlwaysFullColorEffect(LightingEffect effect) =>
        effect is LightingEffect.Rainbow or LightingEffect.ColorCycle;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
