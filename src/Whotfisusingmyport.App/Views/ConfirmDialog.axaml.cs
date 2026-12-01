using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Whotfisusingmyport.App.Views;

/// <summary>
/// 应用内统一风格二次确认框（替代丑陋的 Win32 MessageBoxW，适配深浅主题与跨平台）。
/// 支持危险警告横幅与可选复选框（如“同时结束子进程树”）。
/// </summary>
public partial class ConfirmDialog : Window
{
    public bool Confirmed { get; private set; }
    public bool OptionChecked => OptionCheck.IsChecked == true;

    public ConfirmDialog()
    {
        InitializeComponent();
        Icon = WindowIconHelper.AppIcon;
    }

    public static async Task<(bool Confirmed, bool OptionChecked)> ShowAsync(
        Window owner,
        string title,
        string message,
        string confirmText,
        string cancelText,
        bool isDanger = true,
        string? warningText = null,
        string? optionText = null)
    {
        var dlg = new ConfirmDialog { Title = title };
        dlg.TitleText.Text = title;
        dlg.MessageText.Text = message;
        dlg.ConfirmBtn.Content = confirmText;
        dlg.CancelBtn.Content = cancelText;

        if (!isDanger)
        {
            dlg.ConfirmBtn.Classes.Remove("danger");
            dlg.ConfirmBtn.Classes.Add("accent");
        }

        if (!string.IsNullOrEmpty(warningText))
        {
            dlg.WarningText.Text = warningText;
            dlg.WarningBanner.IsVisible = true;
        }

        if (!string.IsNullOrEmpty(optionText))
        {
            dlg.OptionCheck.Content = optionText;
            dlg.OptionCheck.IsVisible = true;
        }

        await dlg.ShowDialog(owner);
        return (dlg.Confirmed, dlg.OptionChecked);
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close();
    }
}
