using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Whotfisusingmyport.App.ViewModels;
using Whotfisusingmyport.App.Views;

namespace Whotfisusingmyport.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 启动时应用已保存的界面语言
            var settings = Models.AppSettings.Load();
            Localization.Instance.Language = settings.Language == "en" ? UiLanguage.En : UiLanguage.ZhCn;

            // MainWindow 自己创建 ViewModel（含滚动保持等 UI 逻辑）
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
