using System.Windows;
using System.Windows.Controls;
using PrismOS.Models;
using PrismOS.ViewModels;

namespace PrismOS.Views;

public partial class DevicesView : UserControl
{
    public DevicesView()
    {
        InitializeComponent();
    }

    private void RemoveDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LightingDevice device } ||
            DataContext is not DevicesViewModel viewModel)
        {
            return;
        }

        var dialog = new ConfirmationDialog(
            "Remover dispositivo?",
            $"Deseja remover {device.Name} da lista de dispositivos?",
            "Remover");
        if (Window.GetWindow(this) is { } owner)
        {
            dialog.Owner = owner;
        }

        if (dialog.ShowDialog() == true)
        {
            viewModel.RemoveDevice(device);
        }
    }
}
