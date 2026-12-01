using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class StatsTabView : UserControl
{
    private StatsWindowViewModel? _vm;

    public StatsTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = DataContext as StatsWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            PushThemePaints();
            PushAllCharts();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(StatsWindowViewModel.LegendTextPaint):
            case nameof(StatsWindowViewModel.TooltipTextPaint):
            case nameof(StatsWindowViewModel.TooltipBackgroundPaint):
                PushThemePaints();
                break;

            case nameof(StatsWindowViewModel.RecTrendSeries):
            case nameof(StatsWindowViewModel.RecTrendXAxes):
            case nameof(StatsWindowViewModel.RecTrendYAxes):
                RecTrendChart.Series = _vm.RecTrendSeries;
                RecTrendChart.XAxes = _vm.RecTrendXAxes;
                RecTrendChart.YAxes = _vm.RecTrendYAxes;
                break;

            case nameof(StatsWindowViewModel.RecEventRateSeries):
            case nameof(StatsWindowViewModel.RecEventXAxes):
            case nameof(StatsWindowViewModel.RecEventYAxes):
                RecRateChart.Series = _vm.RecEventRateSeries;
                RecRateChart.XAxes = _vm.RecEventXAxes;
                RecRateChart.YAxes = _vm.RecEventYAxes;
                break;
        }
    }

    private void PushThemePaints()
    {
        if (_vm is null) return;

        StatePieChart.LegendTextPaint = _vm.LegendTextPaint;
        StatePieChart.TooltipTextPaint = _vm.TooltipTextPaint;
        StatePieChart.TooltipBackgroundPaint = _vm.TooltipBackgroundPaint;

        TopChart.LegendTextPaint = _vm.LegendTextPaint;
        TopChart.TooltipTextPaint = _vm.TooltipTextPaint;
        TopChart.TooltipBackgroundPaint = _vm.TooltipBackgroundPaint;

        TrendChart.LegendTextPaint = _vm.LegendTextPaint;
        TrendChart.TooltipTextPaint = _vm.TooltipTextPaint;
        TrendChart.TooltipBackgroundPaint = _vm.TooltipBackgroundPaint;

        RecTrendChart.LegendTextPaint = _vm.LegendTextPaint;
        RecTrendChart.TooltipTextPaint = _vm.TooltipTextPaint;
        RecTrendChart.TooltipBackgroundPaint = _vm.TooltipBackgroundPaint;

        RecRateChart.LegendTextPaint = _vm.LegendTextPaint;
        RecRateChart.TooltipTextPaint = _vm.TooltipTextPaint;
        RecRateChart.TooltipBackgroundPaint = _vm.TooltipBackgroundPaint;
    }

    private void PushAllCharts()
    {
        if (_vm is null) return;

        StatePieChart.Series = _vm.LiveStateSeries;

        TopChart.Series = _vm.LiveTopProcess;
        TopChart.XAxes = _vm.LiveTopXAxes;
        TopChart.YAxes = _vm.LiveTopYAxes;

        TrendChart.Series = _vm.LiveTrendSeries;
        TrendChart.XAxes = _vm.LiveTrendXAxes;
        TrendChart.YAxes = _vm.LiveTrendYAxes;

        RecTrendChart.Series = _vm.RecTrendSeries;
        RecTrendChart.XAxes = _vm.RecTrendXAxes;
        RecTrendChart.YAxes = _vm.RecTrendYAxes;

        RecRateChart.Series = _vm.RecEventRateSeries;
        RecRateChart.XAxes = _vm.RecEventXAxes;
        RecRateChart.YAxes = _vm.RecEventYAxes;
    }

    private void OnLiveModeClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.IsLiveMode = true;
    }

    private void OnRecordingModeClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.IsLiveMode = false;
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
            await _vm.LoadFileAsync(files[0].Path.LocalPath);
    }

    private async void OnExportCsvClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var l10n = Localization.Instance;
        var path = await SaveFileAsync(l10n.Get("dialog_export_events"), "events.csv", l10n.Get("dialog_csv"), "*.csv");
        if (path is not null) _vm.ExportEventsCsv(path);
    }

    private async void OnExportJsonClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var l10n = Localization.Instance;
        var path = await SaveFileAsync(l10n.Get("dialog_export_json"), "recording.json", l10n.Get("dialog_json"), "*.json");
        if (path is not null) _vm.ExportJson(path);
    }

    private async void OnExportLiveClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var l10n = Localization.Instance;
        var path = await SaveFileAsync(l10n.Get("dialog_export_live"), "connections.csv", l10n.Get("dialog_csv"), "*.csv");
        if (path is not null) _vm.ExportLiveCsv(path);
    }

    private async Task<string?> SaveFileAsync(string title, string suggested, string filterName, string pattern)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return null;

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggested,
            FileTypeChoices = new[]
            {
                new FilePickerFileType(filterName) { Patterns = new[] { pattern } },
            },
        });
        return file?.Path.LocalPath;
    }
}
