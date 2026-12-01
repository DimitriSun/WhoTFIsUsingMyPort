using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class DetectiveTabView : UserControl
{
    public event Action<int, string, string>? KillProcessRequested;

    public DetectiveTabView()
    {
        InitializeComponent();
    }

    private void OnPortKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is PortDetectiveViewModel vm)
        {
            _ = vm.QueryAsync();
            e.Handled = true;
        }
    }

    private void OnQuickPortClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string input } && !string.IsNullOrWhiteSpace(input) &&
            DataContext is PortDetectiveViewModel vm)
        {
            _ = vm.QueryInputAsync(input);
        }
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && !string.IsNullOrEmpty(path))
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
                catch { }
            }
        }
    }

    private void OnKillProcessClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DetectiveProcessItem item })
            KillProcessRequested?.Invoke(item.Pid, item.Name, item.Path);
    }

    private void OnBatchGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (BatchGrid.SelectedItem is DetectiveBatchItem item && DataContext is PortDetectiveViewModel vm)
            _ = vm.InspectPortAsync(item.Port);
    }

    private void OnBatchInspectRowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int port } && DataContext is PortDetectiveViewModel vm)
            _ = vm.InspectPortAsync(port);
    }

    private void OnBatchContextMenuOpening(object? sender, CancelEventArgs e)
    {
        var item = BatchGrid.SelectedItem as DetectiveBatchItem;
        BatchInspectMenuItem.IsEnabled = item is not null;
        BatchKillMenuItem.IsEnabled = item is { CanKill: true };
    }

    private void OnBatchInspectMenuClick(object? sender, RoutedEventArgs e)
    {
        if (BatchGrid.SelectedItem is DetectiveBatchItem item && DataContext is PortDetectiveViewModel vm)
            _ = vm.InspectPortAsync(item.Port);
    }

    private void OnBatchKillMenuClick(object? sender, RoutedEventArgs e)
    {
        if (BatchGrid.SelectedItem is DetectiveBatchItem { CanKill: true, PrimaryPid: { } pid } item)
            KillProcessRequested?.Invoke(pid, item.PrimaryProcessName, item.PrimaryProcessPath);
    }
}
