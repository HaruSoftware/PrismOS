using System.Windows;
using System.Windows.Controls;
using PrismOS.Models;

namespace PrismOS.Views.Controls;

public partial class DeviceTypeIcon : UserControl
{
    public static readonly DependencyProperty DeviceTypeProperty = DependencyProperty.Register(
        nameof(DeviceType),
        typeof(LightingDeviceType),
        typeof(DeviceTypeIcon),
        new PropertyMetadata(LightingDeviceType.Other, OnDeviceTypeChanged));

    public DeviceTypeIcon()
    {
        InitializeComponent();
        UpdateIcon();
    }

    public LightingDeviceType DeviceType
    {
        get => (LightingDeviceType)GetValue(DeviceTypeProperty);
        set => SetValue(DeviceTypeProperty, value);
    }

    private static void OnDeviceTypeChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        ((DeviceTypeIcon)dependencyObject).UpdateIcon();
    }

    private void UpdateIcon()
    {
        MotherboardIcon.Visibility = DeviceType == LightingDeviceType.Motherboard ? Visibility.Visible : Visibility.Collapsed;
        MemoryIcon.Visibility = DeviceType == LightingDeviceType.Memory ? Visibility.Visible : Visibility.Collapsed;
        MouseIcon.Visibility = DeviceType == LightingDeviceType.Mouse ? Visibility.Visible : Visibility.Collapsed;
        KeyboardIcon.Visibility = DeviceType == LightingDeviceType.Keyboard ? Visibility.Visible : Visibility.Collapsed;
        OtherIcon.Visibility = DeviceType == LightingDeviceType.Other ? Visibility.Visible : Visibility.Collapsed;
    }
}
