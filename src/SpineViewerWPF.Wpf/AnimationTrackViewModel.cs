using System.ComponentModel;
using System.Windows.Input;
using SpineViewerWPF.Core;

namespace SpineViewerWPF.Wpf;

// TASK-084: one row of the Extra tracks list. Row 0 is track 1; the layer's own
// animation is track 0. The layer owns the values.
public sealed class AnimationTrackViewModel : INotifyPropertyChanged
{
    private readonly SceneLayerViewModel layer;
    private readonly int index;

    internal AnimationTrackViewModel(SceneLayerViewModel layer, int index)
    {
        this.layer = layer;
        this.index = index;
        RemoveCommand = new RelayCommand(() => layer.RemoveExtraTrack(index));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Number => index + 1;
    public IReadOnlyList<string> Animations => layer.Animations;
    public ICommand RemoveCommand { get; }

    public string? Animation
    {
        get => Track?.Animation;
        set
        {
            if (value is not null && Track is { } track) layer.SetExtraTrack(index, track with { Animation = value });
        }
    }

    public double Alpha
    {
        get => Track?.Alpha ?? 1;
        set
        {
            if (double.IsFinite(value) && Track is { } track) layer.SetExtraTrack(index, track with { Alpha = Math.Clamp(value, 0, 1) });
            // An out-of-range entry shows the value that was applied.
            Refresh();
        }
    }

    // Null for a row that was just removed while its controls are still bound.
    private AnimationTrackDocument? Track => index < layer.ExtraTracks.Count ? layer.ExtraTracks[index] : null;

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
