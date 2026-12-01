using System.Collections.ObjectModel;
using Whotfisusingmyport.App.Models;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>录制文件列表项。</summary>
public sealed class RecordingFileItem
{
    public required string Path { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public string SizeText => Size >= 1024 * 1024
        ? $"{Size / 1024.0 / 1024.0:F1} MB"
        : $"{Size / 1024.0:F0} KB";
}

/// <summary>录制文件管理：浏览/回放/删除。</summary>
public sealed class RecordingsWindowViewModel : ObservableObject, IDisposable
{
    private string _dirText = "";
    private string _lastDir = "";
    private RecordingFileItem? _selected;
    private readonly Action _langHandler;

    public ObservableCollection<RecordingFileItem> Items { get; } = new();

    public RecordingFileItem? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string DirText
    {
        get => _dirText;
        private set => Set(ref _dirText, value);
    }

    public RelayCommand RefreshCommand { get; }

    public RecordingsWindowViewModel()
    {
        RefreshCommand = new RelayCommand(Refresh);
        Refresh();

        _langHandler = () =>
        {
            if (!string.IsNullOrEmpty(_lastDir))
                DirText = string.Format(Localization.Instance.Get("recs_dir_text"), _lastDir);
        };
        Localization.Instance.LanguageChanged += _langHandler;
    }

    public void Refresh()
    {
        var s = AppSettings.Load();
        var dir = s.RecordingDirectory;
        if (!Path.IsPathRooted(dir)) dir = Path.Combine(AppContext.BaseDirectory, dir);
        _lastDir = dir;
        DirText = string.Format(Localization.Instance.Get("recs_dir_text"), dir);

        Items.Clear();
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir, "*.jsonl").OrderByDescending(f => f))
            {
                var fi = new FileInfo(f);
                Items.Add(new RecordingFileItem { Path = f, Size = fi.Length, Modified = fi.LastWriteTime });
            }
        }
    }

    public void Dispose()
    {
        Localization.Instance.LanguageChanged -= _langHandler;
    }
}
