using Whotfisusingmyport.App.Models;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>设置窗口：录制目录 + 采集间隔 + 语言。</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private string _recordingDirectory;
    private double _intervalSeconds;
    private int _languageIndex;

    public SettingsViewModel(AppSettings settings)
    {
        _recordingDirectory = settings.RecordingDirectory;
        _intervalSeconds = settings.IntervalSeconds;
        _languageIndex = settings.Language == "en" ? 1 : 0;
    }

    public IReadOnlyList<double> Intervals { get; } = new[] { 0.5, 1.0, 2.0, 5.0 };
    public IReadOnlyList<string> LanguageNames { get; } = new[] { "简体中文", "English" };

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

    public int LanguageIndex
    {
        get => _languageIndex;
        set => Set(ref _languageIndex, value);
    }

    public void Save()
    {
        var lang = LanguageIndex == 1 ? UiLanguage.En : UiLanguage.ZhCn;
        Localization.Instance.Language = lang;
        new AppSettings
        {
            RecordingDirectory = RecordingDirectory,
            IntervalSeconds = IntervalSeconds,
            Language = lang == UiLanguage.En ? "en" : "zh",
        }.Save();
    }
}
