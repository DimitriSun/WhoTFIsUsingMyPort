using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class SettingsWindow : Window
{
    public bool Saved { get; private set; }

    public SettingsWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Localization.Instance.Get("settings_dir"),
            AllowMultiple = false,
        });
        if (folders.Count > 0)
            vm.RecordingDirectory = folders[0].Path.LocalPath;
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
        {
            var settings = vm.ToSettings();
            settings.Save();
            Localization.Instance.Language = settings.Language == "en" ? UiLanguage.En : UiLanguage.ZhCn;
            App.ApplyTheme(settings.Theme != "light");
            Saved = true;
        }
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
