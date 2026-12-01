using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.Views;

namespace Whotfisusingmyport.App;

public partial class App : Application
{
    public static event Action<bool>? ThemeChanged;

    public static bool IsDarkTheme =>
        Current?.RequestedThemeVariant != ThemeVariant.Light;

    public static void ApplyTheme(bool dark, bool persist = false)
    {
        if (Current is not null)
            Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        if (persist)
        {
            var s = AppSettings.Load();
            s.Theme = dark ? "dark" : "light";
            s.Save();
        }

        ThemeChanged?.Invoke(dark);
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = AppSettings.Load();
            Localization.Instance.Language = settings.Language == "en" ? UiLanguage.En : UiLanguage.ZhCn;
            RequestedThemeVariant = settings.Theme == "light" ? ThemeVariant.Light : ThemeVariant.Dark;

            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
