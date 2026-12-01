using System.Text.Json;

namespace Whotfisusingmyport.App.Models;

/// <summary>应用设置，持久化到程序根目录 settings.json。</summary>
public sealed class AppSettings
{
    public string RecordingDirectory { get; set; } = "recordings";
    public double IntervalSeconds { get; set; } = 1.0;

    /// <summary>界面语言："zh" 或 "en"。</summary>
    public string Language { get; set; } = "zh";

    /// <summary>主题："dark" 或 "light"。</summary>
    public string Theme { get; set; } = "dark";

    /// <summary>关闭/最小化时是否隐藏到系统托盘以保持后台录制。</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>默认拓扑布局："layered" | "grouped" | "force"。</summary>
    public string DefaultLayout { get; set; } = "layered";

    private static string SettingsPath => Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
