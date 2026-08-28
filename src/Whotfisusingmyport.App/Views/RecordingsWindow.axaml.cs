using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Whotfisusingmyport.App.ViewModels;

namespace Whotfisusingmyport.App.Views;

public partial class RecordingsWindow : Window
{
    private readonly RecordingsWindowViewModel _vm = new();

    public RecordingsWindow()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
        DataContext = _vm;
    }

    private void OnReplayClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.Selected is null) return;
        var win = new ReplayWindow(_vm.Selected.Path);
        win.Show(this);
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.Selected is null) return;
        var l10n = Localization.Instance;
        if (NativeDialog.Confirm(string.Format(l10n.Get("recs_delete_confirm"), _vm.Selected.Name), l10n.Get("recs_confirm")))
        {
            try { File.Delete(_vm.Selected.Path); }
            catch (Exception ex) { NativeDialog.Alert(string.Format(l10n.Get("recs_delete_failed"), ex.Message), l10n.Get("recs_alert")); }
            _vm.Refresh();
        }
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var s = Whotfisusingmyport.App.Models.AppSettings.Load();
        var dir = s.RecordingDirectory;
        if (!Path.IsPathRooted(dir)) dir = Path.Combine(AppContext.BaseDirectory, dir);
        if (Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }
}

/// <summary>原生消息框（Avalonia 无内置 MessageBox，直接调 Win32）。</summary>
internal static class NativeDialog
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    public static bool Confirm(string text, string caption = "确认") =>
        MessageBoxW(IntPtr.Zero, text, caption, 0x24 /* MB_YESNO | MB_ICONQUESTION */) == 6 /* IDYES */;

    public static void Alert(string text, string caption = "提示") =>
        MessageBoxW(IntPtr.Zero, text, caption, 0x40 /* MB_ICONINFORMATION */);
}
