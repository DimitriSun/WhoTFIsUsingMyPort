using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择录制目录",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && DataContext is SettingsViewModel vm)
            vm.RecordingDirectory = folders[0].Path.LocalPath;
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm) vm.Save();
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
