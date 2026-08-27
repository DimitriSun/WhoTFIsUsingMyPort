using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class MainWindow : Window
{
    private ScrollViewer? _scroller;
    private double _savedScroll;

    public MainWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;

        var vm = new MainWindowViewModel();
        DataContext = vm;
        // 自动刷新/过滤重建行时保持滚动位置，避免弹回第一行
        vm.RowsUpdating += () => _savedScroll = GetScroller()?.Offset.Y ?? 0;
        vm.RowsUpdated += () =>
        {
            var scroller = GetScroller();
            if (scroller is null) return;
            Dispatcher.UIThread.Post(() => scroller.Offset = new Vector(0, _savedScroll));
        };
    }

    private ScrollViewer? GetScroller() => _scroller ??= FindScrollViewer(PortGrid);

    private static ScrollViewer? FindScrollViewer(Visual root)
    {
        foreach (var child in root.GetVisualChildren())
        {
            if (child is ScrollViewer sv) return sv;
            var found = FindScrollViewer(child);
            if (found is not null) return found;
        }
        return null;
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
