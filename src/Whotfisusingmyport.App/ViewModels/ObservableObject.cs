using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Whotfisusingmyport.App.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <summary>本地化实例（所有 VM 可用，XAML 绑定 L10n.XXX）。</summary>
    public Localization L10n => Localization.Instance;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}
