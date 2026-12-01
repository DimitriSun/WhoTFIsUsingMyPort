using Whotfisusingmyport.App.Models;

namespace Whotfisusingmyport.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private string _recordingDirectory;
    private double _intervalSeconds;
    private int _languageIndex;
    private int _themeIndex;
    private bool _minimizeToTray;
    private int _layoutIndex;

    public SettingsViewModel(AppSettings current)
    {
        _recordingDirectory = current.RecordingDirectory;
        _intervalSeconds = current.IntervalSeconds;
        _languageIndex = current.Language == "en" ? 1 : 0;
        _themeIndex = current.Theme == "light" ? 1 : 0;
        _minimizeToTray = current.MinimizeToTray;
        _layoutIndex = current.DefaultLayout switch
        {
            "grouped" => 1,
            "force" => 2,
            _ => 0,
        };
    }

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

    public int ThemeIndex
    {
        get => _themeIndex;
        set => Set(ref _themeIndex, value);
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set => Set(ref _minimizeToTray, value);
    }

    public int LayoutIndex
    {
        get => _layoutIndex;
        set => Set(ref _layoutIndex, value);
    }

    public IReadOnlyList<double> Intervals { get; } = new[] { 0.5, 1.0, 2.0, 5.0 };
    public IReadOnlyList<string> LanguageNames { get; } = new[] { "简体中文", "English" };

    public IReadOnlyList<string> ThemeNames => new[]
    {
        Localization.Instance.Get("theme_dark"),
        Localization.Instance.Get("theme_light"),
    };

    public IReadOnlyList<string> LayoutNames => new[]
    {
        Localization.Instance.Get("topo_layout_layered"),
        Localization.Instance.Get("topo_layout_grouped"),
        Localization.Instance.Get("topo_layout_force"),
    };

    public AppSettings ToSettings() => new()
    {
        RecordingDirectory = string.IsNullOrWhiteSpace(RecordingDirectory) ? "recordings" : RecordingDirectory.Trim(),
        IntervalSeconds = Math.Max(0.2, IntervalSeconds),
        Language = LanguageIndex == 1 ? "en" : "zh",
        Theme = ThemeIndex == 1 ? "light" : "dark",
        MinimizeToTray = MinimizeToTray,
        DefaultLayout = LayoutIndex switch
        {
            1 => "grouped",
            2 => "force",
            _ => "layered",
        },
    };
}
