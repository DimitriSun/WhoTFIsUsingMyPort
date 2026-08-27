using Whotfisusingmyport.App.Models;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>设置窗口：录制目录 + 采集间隔。</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private string _recordingDirectory;
    private double _intervalSeconds;

    public SettingsViewModel(AppSettings settings)
    {
        _recordingDirectory = settings.RecordingDirectory;
        _intervalSeconds = settings.IntervalSeconds;
    }

    public IReadOnlyList<double> Intervals { get; } = new[] { 0.5, 1.0, 2.0, 5.0 };

    public string RecordingDirectory
    {
        get => _recordingDirectory;
        set => Set(ref _recordingDirectory, value);
    }

    public double IntervalSeconds
    {
        get => _intervalSeconds;
        set => Set(ref _intervalSeconds, value);
    }

    public void Save() =>
        new AppSettings { RecordingDirectory = RecordingDirectory, IntervalSeconds = IntervalSeconds }.Save();
}
