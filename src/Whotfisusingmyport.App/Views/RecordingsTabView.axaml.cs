using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Whotfisusingmyport.App.Models;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class RecordingsTabView : UserControl
{
    public event Action<string>? ReplayFileRequested;

    public RecordingsTabView()
    {
        InitializeComponent();
    }

    private void OnReplayClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RecordingsWindowViewModel { Selected: { } sel })
            ReplayFileRequested?.Invoke(sel.Path);
    }

    private void OnGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is RecordingsWindowViewModel { Selected: { } sel })
            ReplayFileRequested?.Invoke(sel.Path);
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not RecordingsWindowViewModel { Selected: { } sel } vm) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var l10n = Localization.Instance;
        var (confirmed, _) = await ConfirmDialog.ShowAsync(
            owner,
            l10n.Get("recs_confirm"),
            string.Format(l10n.Get("recs_delete_confirm"), sel.Name),
            l10n.Get("recs_delete"),
            l10n.Get("kill_cancel_btn"),
            isDanger: true);

        if (!confirmed) return;

        try
        {
            File.Delete(sel.Path);
        }
        catch (Exception ex)
        {
            await ConfirmDialog.ShowAsync(
                owner,
                l10n.Get("recs_alert"),
                string.Format(l10n.Get("recs_delete_failed"), ex.Message),
                "OK",
                l10n.Get("kill_cancel_btn"),
                isDanger: false);
        }
        vm.Refresh();
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var s = AppSettings.Load();
        var dir = s.RecordingDirectory;
        if (!Path.IsPathRooted(dir)) dir = Path.Combine(AppContext.BaseDirectory, dir);
        Directory.CreateDirectory(dir);
        try { Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true }); }
        catch { }
    }
}
