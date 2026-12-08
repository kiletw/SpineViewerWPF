using System.ComponentModel;

namespace SpineViewerWPF.Wpf;

// TASK-083: one row of the Combine skins list. The layer's main skin is always
// included and cannot be unchecked here.
public sealed class SkinOptionViewModel : INotifyPropertyChanged
{
    private readonly SceneLayerViewModel layer;

    internal SkinOptionViewModel(SceneLayerViewModel layer, string name)
    {
        this.layer = layer;
        Name = name;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public bool CanToggle => layer.SelectedSkin != Name;
    public bool IsIncluded
    {
        get => layer.AppliedSkins.Contains(Name, StringComparer.Ordinal);
        set => layer.SetExtraSkin(Name, value);
    }

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
