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

    private void SceneSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: LightingDevice device, SelectedValue: string sceneId } &&
            DataContext is DevicesViewModel viewModel &&
            device.SceneId != sceneId)
        {
            viewModel.AssignScene(device, sceneId);
        }
    }
}
