using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
    }

    private void OnDetectiveClick(object? sender, RoutedEventArgs e)
    {
        OpenDetective(null);
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var vm = new SettingsViewModel(AppSettings.Load());
        var win = new SettingsWindow { DataContext = vm };
        win.ShowDialog(this);
    }

    private void OnReplayClick(object? sender, RoutedEventArgs e)
    {
        var win = new ReplayWindow();
        win.Show(this);
    }

    private void OnTopologyClick(object? sender, RoutedEventArgs e)
    {
        var win = new TopologyWindow();
        win.Show(this);
    }

    private void OnStatsClick(object? sender, RoutedEventArgs e)
    {
        var win = new StatsWindow();
        win.Show(this);
    }

    private void OnRecordingsClick(object? sender, RoutedEventArgs e)
    {
        var win = new RecordingsWindow();
        win.Show(this);
    }

    private void OnGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row)
            OpenDetective(row.LocalPort);
    }

    private void OpenDetective(int? port)
    {
        var vm = new PortDetectiveViewModel(port);
        var win = new PortDetectiveWindow { DataContext = vm };
        win.Show(this);
    }
}
