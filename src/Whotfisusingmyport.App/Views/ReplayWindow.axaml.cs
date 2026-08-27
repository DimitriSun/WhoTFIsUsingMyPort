using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class ReplayWindow : Window
{
    private readonly ReplayWindowViewModel _vm = new();

    public ReplayWindow() : this(null) { }

    public ReplayWindow(string? initialFile = null)
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
        DataContext = _vm;
        _vm.PropertyChanged += OnVmPropertyChanged;
        Timeline.SeekRequested += (_, seconds) => _vm.Seek(seconds);
        if (initialFile is not null)
        {
            _vm.LoadFile(initialFile);
            Timeline.Focus();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ReplayWindowViewModel.Graph):
                Topology.Graph = _vm.Graph;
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
        if (files.Count > 0)
        {
            _vm.LoadFile(files[0].Path.LocalPath);
            Timeline.Focus(); // 加载后 ←/→ 键可直接微调时间轴
        }
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e) => _vm.TogglePlay();
    private void OnSpeed1(object? sender, RoutedEventArgs e) => _vm.SetSpeed(1);
    private void OnSpeed2(object? sender, RoutedEventArgs e) => _vm.SetSpeed(2);
    private void OnSpeed4(object? sender, RoutedEventArgs e) => _vm.SetSpeed(4);
}
