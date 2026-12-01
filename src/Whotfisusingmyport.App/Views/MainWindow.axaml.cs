using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.ViewModels;
using Whotfisusingmyport.Core.Collectors;

namespace Whotfisusingmyport.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private double _savedScroll;
    private ScrollBar? _vScrollBar;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _trayShowItem;
    private NativeMenuItem? _trayRecItem;
    private NativeMenuItem? _trayExitItem;
    private bool _forceExit;

    public MainWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;

        _vm = new MainWindowViewModel();
        DataContext = _vm;

        // 保持 DataGrid 滚动位置
        _vm.RowsUpdating += () =>
        {
            _vScrollBar = FindVerticalScrollBar(PortGrid);
            _savedScroll = _vScrollBar?.Value ?? 0;
        };
        _vm.RowsUpdated += () =>
        {
            if (_vScrollBar is null) return;
            Dispatcher.UIThread.Post(() => _vScrollBar.Value = _savedScroll);
        };

        // 跨标签页工作流联动（Fiddler 风格一体化体验）
        TopologyTab.InspectPortRequested += port => _vm.OpenDetectiveForPort(port);
        TopologyTab.KillProcessRequested += (pid, name, path) => _ = ConfirmAndKillProcessAsync(pid, name, path);
        DetectiveTab.KillProcessRequested += (pid, name, path) => _ = ConfirmAndKillProcessAsync(pid, name, path);
        RecordingsTab.ReplayFileRequested += path => _vm.OpenReplayFile(path);
        ProcessTree.InspectPortRequested += port => _vm.OpenDetectiveForPort(port);
        ProcessTree.LocateInTopologyRequested += query =>
        {
            _vm.ActiveTab = 1;
            Dispatcher.UIThread.Post(() => TopologyTab.FocusSearchTerm(query));
        };
        ProcessTree.KillProcessRequested += (pid, name, path) => _ = ConfirmAndKillProcessAsync(pid, name, path);

        // 初始化系统托盘
        SetupTrayIcon();
        _vm.RecordingOrStatusChanged += UpdateTrayMenuAndTooltip;
        Localization.Instance.LanguageChanged += UpdateTrayMenuAndTooltip;
    }

    // ---------- 系统托盘（后台录制常驻） ----------

    private void SetupTrayIcon()
    {
        var l10n = Localization.Instance;
        _trayShowItem = new NativeMenuItem(l10n.Get("tray_show"));
        _trayShowItem.Click += (_, _) => RestoreFromTray();

        _trayRecItem = new NativeMenuItem(l10n.Get("tray_start_rec"));
        _trayRecItem.Click += (_, _) => _vm.ToggleRecording();

        _trayExitItem = new NativeMenuItem(l10n.Get("tray_exit"));
        _trayExitItem.Click += (_, _) => ExitApplication();

        var menu = new NativeMenu();
        menu.Add(_trayShowItem);
        menu.Add(_trayRecItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(_trayExitItem);

        _trayIcon = new TrayIcon
        {
            Icon = WindowIconHelper.AppIcon,
            ToolTipText = l10n.Get("tray_tip_idle"),
            Menu = menu,
            IsVisible = true,
        };
        _trayIcon.Clicked += (_, _) => RestoreFromTray();

        if (Application.Current is not null)
        {
            var icons = new TrayIcons { _trayIcon };
            TrayIcon.SetIcons(Application.Current, icons);
        }
    }

    private void UpdateTrayMenuAndTooltip()
    {
        if (_trayIcon is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            var l10n = Localization.Instance;
            if (_trayShowItem is not null) _trayShowItem.Header = l10n.Get("tray_show");
            if (_trayExitItem is not null) _trayExitItem.Header = l10n.Get("tray_exit");

            if (_vm.IsRecording)
            {
                if (_trayRecItem is not null) _trayRecItem.Header = l10n.Get("tray_stop_rec");
                var elapsed = DateTime.Now - _vm.Monitor.Recorder.StartedAt;
                _trayIcon.ToolTipText = string.Format(l10n.Get("tray_tip_rec"), elapsed.ToString(@"mm\:ss"));
            }
            else
            {
                if (_trayRecItem is not null) _trayRecItem.Header = l10n.Get("tray_start_rec");
                _trayIcon.ToolTipText = l10n.Get("tray_tip_idle");
            }
        });
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _forceExit = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_forceExit)
        {
            var settings = AppSettings.Load();
            if (settings.MinimizeToTray || _vm.IsRecording)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
        }

        // 真正退出：收口录制、清理托盘图标与全部定时器/事件
        _vm.RecordingOrStatusChanged -= UpdateTrayMenuAndTooltip;
        Localization.Instance.LanguageChanged -= UpdateTrayMenuAndTooltip;
        _vm.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        base.OnClosing(e);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    // ---------- 顶部工具栏事件 ----------

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var vm = new SettingsViewModel(AppSettings.Load());
        var win = new SettingsWindow { DataContext = vm };
        await win.ShowDialog(this);
        if (win.Saved)
            _vm.RecordingsVm.Refresh();
    }

    private void OnMinimizeToTrayClick(object? sender, RoutedEventArgs e) => HideToTray();

    // ---------- 端口列表双击 & 右键菜单 ----------

    private void OnGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row)
            _vm.OpenDetectiveForPort(row.LocalPort);
    }

    private void OnCtxDetectiveClick(object? sender, RoutedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row)
            _vm.OpenDetectiveForPort(row.LocalPort);
    }

    private void OnCtxLocateTopoClick(object? sender, RoutedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row)
        {
            _vm.ActiveTab = 1;
            string query = row.IsListening ? row.LocalPort.ToString() : row.ProcessName;
            Dispatcher.UIThread.Post(() => TopologyTab.FocusSearchTerm(query));
        }
    }

    private async void OnCtxCopyAddrClick(object? sender, RoutedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row && Clipboard is not null)
            await Clipboard.SetTextAsync(row.Local);
    }

    private async void OnCtxCopyCmdClick(object? sender, RoutedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row && Clipboard is not null)
            await Clipboard.SetTextAsync(string.IsNullOrEmpty(row.CommandLine) ? row.ProcessPath : row.CommandLine);
    }

    private void OnCtxOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row && !string.IsNullOrEmpty(row.ProcessPath))
        {
            var dir = Path.GetDirectoryName(row.ProcessPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.ProcessPath}\"") { UseShellExecute = true }); }
                catch { }
            }
        }
    }

    private async void OnCtxKillProcClick(object? sender, RoutedEventArgs e)
    {
        if (PortGrid.SelectedItem is PortRowViewModel row)
            await ConfirmAndKillProcessAsync(row.Pid, row.ProcessName, row.ProcessPath);
    }

    // ---------- 结束进程二次确认 ----------

    private async Task ConfirmAndKillProcessAsync(int pid, string processName, string processPath)
    {
        var l10n = Localization.Instance;
        if (pid <= 4)
        {
            await ConfirmDialog.ShowAsync(
                this,
                l10n.Get("kill_title"),
                l10n.Get("kill_kernel_blocked"),
                "OK",
                l10n.Get("kill_cancel_btn"),
                isDanger: false);
            return;
        }

        string? warning = ProcessController.IsProtectedSystemProcess(pid, processName)
            ? l10n.Get("kill_sys_warning")
            : null;

        string ports = _vm.GetListeningPortsSummary(pid);
        string message = string.Format(
            l10n.Get("kill_details"),
            processName,
            pid,
            string.IsNullOrEmpty(processPath) ? "-" : processPath,
            ports);

        var (confirmed, entireTree) = await ConfirmDialog.ShowAsync(
            this,
            l10n.Get("kill_title"),
            message,
            l10n.Get("kill_confirm_btn"),
            l10n.Get("kill_cancel_btn"),
            isDanger: true,
            warningText: warning,
            optionText: l10n.Get("kill_tree_option"));

        if (!confirmed) return;

        var res = _vm.ExecuteKillProcess(pid, processName, entireTree);
        if (!res.Success)
        {
            await ConfirmDialog.ShowAsync(
                this,
                l10n.Get("recs_alert"),
                string.Format(l10n.Get("kill_failed"), res.ErrorMessage),
                "OK",
                l10n.Get("kill_cancel_btn"),
                isDanger: false);
        }
        else if (_vm.IsDetectiveTab)
        {
            _ = _vm.DetectiveVm.QueryAsync();
        }
    }

    private static ScrollBar? FindVerticalScrollBar(Visual root) =>
        root.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(sb => sb.Orientation == Orientation.Vertical);
}
