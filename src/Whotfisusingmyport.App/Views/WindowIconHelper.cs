using Avalonia.Controls;
using Avalonia.Platform;

namespace Whotfisusingmyport.App.Views;

/// <summary>应用窗口图标（从内嵌资源加载）。</summary>
public static class WindowIconHelper
{
    private static WindowIcon? _icon;

    public static WindowIcon AppIcon =>
        _icon ??= new WindowIcon(AssetLoader.Open(new Uri("avares://WhoTFIsUsingMyPort/Assets/app.png")));
}
