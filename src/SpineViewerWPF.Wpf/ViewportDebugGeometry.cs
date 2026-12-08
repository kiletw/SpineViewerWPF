using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SpineViewerWPF.Application;

namespace SpineViewerWPF.Wpf;

// TASK-079: preview-only debug geometry for every visible layer: skeleton bounds
// and bones, drawn in scene space (SceneCamera) through each layer's position,
// scale, flips, and rotation. Like the viewport guides, this is a WPF visual
// that never reaches Screenshot or export output.
public sealed class ViewportDebugGeometry : FrameworkElement
{
    public static readonly DependencyProperty ZoomProperty = Register(nameof(Zoom), 1d);
    public static readonly DependencyProperty PanXProperty = Register(nameof(PanX), 0d);
    public static readonly DependencyProperty PanYProperty = Register(nameof(PanY), 0d);
    public static readonly DependencyProperty ShowBonesProperty = Register(nameof(ShowBones), false);
    public static readonly DependencyProperty ShowBoundsProperty = Register(nameof(ShowBounds), false);
    public static readonly DependencyProperty LayersProperty = DependencyProperty.Register(
        nameof(Layers),
        typeof(IEnumerable),
        typeof(ViewportDebugGeometry),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnLayersChanged));

    private const double JointRadius = 2.5;
    private static readonly Pen BonePen = FrozenPen(Color.FromArgb(230, 0x6F, 0xC3, 0xFF), 1.5, null);
    private static readonly Brush JointBrush = Frozen(new SolidColorBrush(Color.FromArgb(240, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen JointPen = FrozenPen(Color.FromArgb(230, 0x2B, 0x6C, 0xA3), 1, null);
    private static readonly Pen BoundsPen = FrozenPen(Color.FromArgb(220, 0xF0, 0xA0, 0x50), 1, new DashStyle([4, 3], 0));

    private readonly HashSet<SceneLayerViewModel> observed = [];

    public ViewportDebugGeometry()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public double PanX { get => (double)GetValue(PanXProperty); set => SetValue(PanXProperty, value); }
    public double PanY { get => (double)GetValue(PanYProperty); set => SetValue(PanYProperty, value); }
    public bool ShowBones { get => (bool)GetValue(ShowBonesProperty); set => SetValue(ShowBonesProperty, value); }
    public bool ShowBounds { get => (bool)GetValue(ShowBoundsProperty); set => SetValue(ShowBoundsProperty, value); }
    public IEnumerable? Layers { get => (IEnumerable?)GetValue(LayersProperty); set => SetValue(LayersProperty, value); }

    protected override void OnRender(DrawingContext context)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (!ShowBones && !ShowBounds || Layers is null) return;
        if (width <= 0 || height <= 0 || !double.IsFinite(Zoom) || Zoom <= 0) return;
        context.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        foreach (var layer in Layers.OfType<SceneLayerViewModel>())
        {
            if (!layer.IsVisible || layer.PreviewScene is not { } scene) continue;
            var document = layer.ToDocument();
            Point View(double skeletonX, double skeletonY)
            {
                var (x, y) = SceneCamera.ToScene(document, skeletonX, skeletonY);
                return new Point(width / 2 + PanX + x * Zoom, height / 2 + PanY + y * Zoom);
            }

            if (ShowBounds && ViewportMath.HasBounds(scene))
            {
                var corners = new[]
                {
                    View(scene.BoundsX, scene.BoundsY),
                    View(scene.BoundsX + scene.BoundsWidth, scene.BoundsY),
                    View(scene.BoundsX + scene.BoundsWidth, scene.BoundsY + scene.BoundsHeight),
                    View(scene.BoundsX, scene.BoundsY + scene.BoundsHeight)
                };
                var outline = new StreamGeometry();
                using (var stream = outline.Open())
                {
                    stream.BeginFigure(corners[0], false, true);
                    stream.PolyLineTo(corners[1..], true, false);
                }
                outline.Freeze();
                context.DrawGeometry(null, BoundsPen, outline);
            }

            if (ShowBones && scene.Bones is { } bones)
            {
                foreach (var bone in bones)
                {
                    if (!float.IsFinite(bone.X) || !float.IsFinite(bone.Y)
                        || !float.IsFinite(bone.TipX) || !float.IsFinite(bone.TipY))
                        continue;
                    var joint = View(bone.X, bone.Y);
                    var tip = View(bone.TipX, bone.TipY);
                    if ((tip - joint).Length >= JointRadius) context.DrawLine(BonePen, joint, tip);
                }
                foreach (var bone in bones)
                {
                    if (!float.IsFinite(bone.X) || !float.IsFinite(bone.Y)) continue;
                    context.DrawEllipse(JointBrush, JointPen, View(bone.X, bone.Y), JointRadius, JointRadius);
                }
            }
        }
        context.Pop();
    }

    // Redraw when the layer list, a layer's published scene, or its transform changes.
    private static void OnLayersChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        var overlay = (ViewportDebugGeometry)owner;
        if (args.OldValue is INotifyCollectionChanged oldCollection) oldCollection.CollectionChanged -= overlay.OnCollectionChanged;
        if (args.NewValue is INotifyCollectionChanged newCollection) newCollection.CollectionChanged += overlay.OnCollectionChanged;
        overlay.Observe();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        Observe();
        InvalidateVisual();
    }

    private void Observe()
    {
        var current = Layers?.OfType<SceneLayerViewModel>().ToHashSet() ?? [];
        foreach (var layer in observed.Where(layer => !current.Contains(layer)).ToArray())
        {
            layer.PropertyChanged -= OnLayerChanged;
            observed.Remove(layer);
        }
        foreach (var layer in current.Where(observed.Add))
            layer.PropertyChanged += OnLayerChanged;
    }

    private void OnLayerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (ShowBones || ShowBounds) InvalidateVisual();
    }

    private static DependencyProperty Register<T>(string name, T defaultValue) =>
        DependencyProperty.Register(
            name,
            typeof(T),
            typeof(ViewportDebugGeometry),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Pen FrozenPen(Color color, double thickness, DashStyle? dash)
    {
        var pen = new Pen(new SolidColorBrush(color), thickness);
        if (dash is not null) pen.DashStyle = dash;
        pen.Freeze();
        return pen;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
