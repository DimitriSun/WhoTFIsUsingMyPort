using System.ComponentModel;
using Avalonia.Controls;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class TopologyWindow : Window
{
    private readonly TopologyWindowViewModel _vm = new();

    public TopologyWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
        DataContext = _vm;
        _vm.PropertyChanged += OnVmPropertyChanged;
        Loaded += (_, _) => _ = _vm.CaptureAsync(); // 打开即刷新，确保有数据
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TopologyWindowViewModel.Graph))
            Topology.Graph = _vm.Graph;
    }
}
