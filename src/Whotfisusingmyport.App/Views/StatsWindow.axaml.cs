using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class StatsWindow : Window
{
    private readonly StatsWindowViewModel _vm = new();

    public StatsWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
        DataContext = _vm;
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开录制文件",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("JSONL 录制") { Patterns = new[] { "*.jsonl" } },
                new FilePickerFileType("所有文件") { Patterns = new[] { "*" } },
            },
        });
        if (files.Count > 0) _vm.LoadFile(files[0].Path.LocalPath);
    }

    private async void OnExportCsvClick(object? sender, RoutedEventArgs e)
    {
        var path = await SaveFile("导出事件 CSV", "events.csv", "CSV 文件", "*.csv");
        if (path is not null) _vm.ExportEventsCsv(path);
    }

    private async void OnExportJsonClick(object? sender, RoutedEventArgs e)
    {
        var path = await SaveFile("导出 JSON", "recording.json", "JSON 文件", "*.json");
        if (path is not null) _vm.ExportJson(path);
    }

    private async void OnExportLiveClick(object? sender, RoutedEventArgs e)
    {
        var path = await SaveFile("导出实时连接表 CSV", "connections.csv", "CSV 文件", "*.csv");
        if (path is not null) _vm.ExportLiveCsv(path);
    }

    private async Task<string?> SaveFile(string title, string suggested, string filterName, string pattern)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggested,
            FileTypeChoices = new[] { new FilePickerFileType(filterName) { Patterns = new[] { pattern } } },
        });
        return file?.Path.LocalPath;
    }
}
