using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class ProcessTreeView : UserControl
{
    public event Action<int>? InspectPortRequested;
    public event Action<string>? LocateInTopologyRequested;
    public event Action<int, string, string>? KillProcessRequested;

    public ProcessTreeView()
    {
        InitializeComponent();
    }

    private void OnChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid } && DataContext is ProcessTreeViewModel vm)
        {
            vm.ToggleExpand(pid);
            e.Handled = true;
        }
    }

    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>() is not null)
            return;

        if (TreeGrid.SelectedItem is not ProcessTreeNodeRow row)
            return;

        if (row.FirstListeningPort is { } port)
            InspectPortRequested?.Invoke(port);
        else if (row.HasChildren && DataContext is ProcessTreeViewModel vm)
            vm.ToggleExpand(row.Pid);
    }

    private void OnContextMenuOpening(object? sender, CancelEventArgs e)
    {
        var row = TreeGrid.SelectedItem as ProcessTreeNodeRow;
        bool hasRow = row is not null;
        CtxInspectItem.IsEnabled = row?.FirstListeningPort is not null;
        CtxLocateItem.IsEnabled = hasRow;
        CtxCopyCmdItem.IsEnabled = hasRow && (!string.IsNullOrEmpty(row!.CommandLine) || row.HasPath);
        CtxOpenFolderItem.IsEnabled = row is { HasPath: true };
        CtxKillItem.IsEnabled = row is { CanKill: true };
    }

    private void OnCtxInspectClick(object? sender, RoutedEventArgs e)
    {
        if (TreeGrid.SelectedItem is ProcessTreeNodeRow { FirstListeningPort: { } port })
            InspectPortRequested?.Invoke(port);
    }

    private void OnCtxLocateTopoClick(object? sender, RoutedEventArgs e)
    {
        if (TreeGrid.SelectedItem is ProcessTreeNodeRow row)
            LocateInTopologyRequested?.Invoke(row.Name);
    }

    private async void OnCtxCopyCmdClick(object? sender, RoutedEventArgs e)
    {
        if (TreeGrid.SelectedItem is not ProcessTreeNodeRow row)
            return;

        string text = !string.IsNullOrEmpty(row.CommandLine) ? row.CommandLine : row.Path;
        if (string.IsNullOrEmpty(text))
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(text);
    }

    private void OnCtxOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (TreeGrid.SelectedItem is ProcessTreeNodeRow { HasPath: true } row)
        {
            var dir = Path.GetDirectoryName(row.Path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.Path}\"") { UseShellExecute = true }); }
                catch { }
            }
        }
    }

    private void OnCtxKillClick(object? sender, RoutedEventArgs e)
    {
        if (TreeGrid.SelectedItem is ProcessTreeNodeRow { CanKill: true } row)
            KillProcessRequested?.Invoke(row.Pid, row.Name, row.Path);
    }
}
