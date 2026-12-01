using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;
using Whotfisusingmyport.Core.Topology;

namespace Whotfisusingmyport.App.Views;

public partial class TopologyTabView : UserControl
{
    private TopologyWindowViewModel? _vm;

    public event Action<int>? InspectPortRequested;
    public event Action<int, string, string>? KillProcessRequested;

    public TopologyTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        TopologyCanvas.NodeSelected += (_, node) =>
        {
            if (_vm is not null) _vm.SelectedNode = node;
        };
        TopologyCanvas.NodeDoubleClicked += (_, node) =>
        {
            if (node.Port is { } port && port > 0)
                InspectPortRequested?.Invoke(port);
        };
    }

    public void FocusSearchTerm(string query)
    {
        if (_vm is null) return;
        _vm.SearchQuery = query;
        TopologyCanvas.SearchQuery = query;
        TopologyCanvas.FocusFirstSearchMatch();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = DataContext as TopologyWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            TopologyCanvas.LayoutMode = _vm.LayoutMode;
            TopologyCanvas.Graph = _vm.Graph;
            TopologyCanvas.SearchQuery = _vm.SearchQuery;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(TopologyWindowViewModel.Graph):
                TopologyCanvas.Graph = _vm.Graph;
                break;
            case nameof(TopologyWindowViewModel.LayoutMode):
                TopologyCanvas.LayoutMode = _vm.LayoutMode;
                break;
            case nameof(TopologyWindowViewModel.SearchQuery):
                TopologyCanvas.SearchQuery = _vm.SearchQuery;
                break;
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TopologyCanvas.FocusFirstSearchMatch();
            e.Handled = true;
        }
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => TopologyCanvas.ZoomIn();
    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => TopologyCanvas.ZoomOut();
    private void OnFitClick(object? sender, RoutedEventArgs e) => TopologyCanvas.FitToView();

    private async void OnExportPngClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var l10n = Localization.Instance;
        var path = await SaveExportFileAsync(
            l10n.Get("dialog_export_png"),
            $"topology_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            "png",
            l10n.Get("dialog_png"),
            "*.png");
        if (path is null) return;

        bool ok = TopologyCanvas.ExportPng(path, 2560, 1440);
        _vm.Status = ok
            ? string.Format(l10n.Get("topo_export_ok"), Path.GetFileName(path))
            : string.Format(l10n.Get("topo_export_failed"), l10n.Get("topo_no_data"));
    }

    private async void OnExportSvgClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var l10n = Localization.Instance;
        var path = await SaveExportFileAsync(
            l10n.Get("dialog_export_svg"),
            $"topology_{DateTime.Now:yyyyMMdd_HHmmss}.svg",
            "svg",
            l10n.Get("dialog_svg"),
            "*.svg");
        if (path is null) return;

        bool ok = TopologyCanvas.ExportSvg(path, 1920, 1080);
        _vm.Status = ok
            ? string.Format(l10n.Get("topo_export_ok"), Path.GetFileName(path))
            : string.Format(l10n.Get("topo_export_failed"), l10n.Get("topo_no_data"));
    }

    private async Task<string?> SaveExportFileAsync(string title, string suggested, string defaultExt, string filterName, string pattern)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return null;

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggested,
            DefaultExtension = defaultExt,
            FileTypeChoices = new[]
            {
                new FilePickerFileType(filterName) { Patterns = new[] { pattern } },
            },
        });
        return file?.Path.LocalPath;
    }

    private void OnInspectPortClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedPort is { } port && port > 0)
            InspectPortRequested?.Invoke(port);
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var path = _vm?.SelectedPathDisplay;
        if (!string.IsNullOrEmpty(path))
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
        if (_vm?.SelectedPid is { } pid && pid > 4)
        {
            var name = !string.IsNullOrEmpty(_vm.SelectedGroupText) ? _vm.SelectedGroupText : _vm.SelectedLabel;
            KillProcessRequested?.Invoke(pid, name, _vm.SelectedPathDisplay);
        }
    }
}
