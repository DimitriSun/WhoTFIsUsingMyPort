using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class ReplayTabView : UserControl
{
    private ReplayWindowViewModel? _vm;

    public ReplayTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Timeline.SeekRequested += (_, seconds) => _vm?.Seek(seconds);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = DataContext as ReplayWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            TopologyCanvas.LayoutMode = _vm.LayoutMode;
            TopologyCanvas.Graph = _vm.Graph;
            Timeline.Duration = _vm.Duration;
            Timeline.StartTime = _vm.StartTime;
            Timeline.Position = _vm.Position;
            Timeline.Markers = _vm.Markers;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(ReplayWindowViewModel.Graph):
                TopologyCanvas.Graph = _vm.Graph;
                break;
            case nameof(ReplayWindowViewModel.LayoutMode):
                TopologyCanvas.LayoutMode = _vm.LayoutMode;
                break;
            case nameof(ReplayWindowViewModel.Duration):
                Timeline.Duration = _vm.Duration;
                break;
            case nameof(ReplayWindowViewModel.StartTime):
                Timeline.StartTime = _vm.StartTime;
                break;
            case nameof(ReplayWindowViewModel.Position):
                Timeline.Position = _vm.Position;
                break;
            case nameof(ReplayWindowViewModel.Markers):
                Timeline.Markers = _vm.Markers;
                break;
        }
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var l10n = Localization.Instance;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = l10n.Get("dialog_open_rec"),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(l10n.Get("dialog_jsonl")) { Patterns = new[] { "*.jsonl" } },
                new FilePickerFileType(l10n.Get("dialog_all_files")) { Patterns = new[] { "*" } },
            },
        });
        if (files.Count > 0)
        {
            await _vm.LoadFileAsync(files[0].Path.LocalPath);
            Timeline.Focus();
        }
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e) => _vm?.TogglePlay();
    private void OnSpeed1(object? sender, RoutedEventArgs e) => _vm?.SetSpeed(1);
    private void OnSpeed2(object? sender, RoutedEventArgs e) => _vm?.SetSpeed(2);
    private void OnSpeed4(object? sender, RoutedEventArgs e) => _vm?.SetSpeed(4);
    private void OnShowTopoClick(object? sender, RoutedEventArgs e) { if (_vm is not null) _vm.ShowConnectionsTab = false; }
    private void OnShowConnsClick(object? sender, RoutedEventArgs e) { if (_vm is not null) _vm.ShowConnectionsTab = true; }

    private async void OnExportPngClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var l10n = Localization.Instance;
        var path = await SaveExportFileAsync(
            l10n.Get("dialog_export_png"),
            $"replay_topology_{DateTime.Now:yyyyMMdd_HHmmss}.png",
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
            $"replay_topology_{DateTime.Now:yyyyMMdd_HHmmss}.svg",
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
}
