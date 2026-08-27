using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class MainWindow : Window
{
    private double _savedScroll;
    private ScrollBar? _vScrollBar;

    public MainWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;

        var vm = new MainWindowViewModel();
        DataContext = vm;
        // 自动刷新/过滤重建行时保持滚动位置，避免弹回第一行
        // DataGrid 用 DataGridRowsPresenter 虚拟化行（无 ScrollViewer），滚动位置在模板内 ScrollBar.Value
        vm.RowsUpdating += () =>
        {
            _vScrollBar = FindVerticalScrollBar(PortGrid);
            _savedScroll = _vScrollBar?.Value ?? 0;
        };
        vm.RowsUpdated += () =>
        {
            if (_vScrollBar is null) return;
            Dispatcher.UIThread.Post(() => _vScrollBar.Value = _savedScroll);
        };
    }

    private static ScrollBar? FindVerticalScrollBar(Visual root) =>
        root.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(sb => sb.Orientation == Orientation.Vertical);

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
