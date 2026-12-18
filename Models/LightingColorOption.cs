using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PrismOS.Models;

public sealed class LightingColorOption : INotifyPropertyChanged
{
    private bool _isSelected;

    public LightingColorOption(Color color, bool isSelected = false)
    {
        Color = color;
        _isSelected = isSelected;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Color Color { get; }

    public Brush Brush => new SolidColorBrush(Color);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
