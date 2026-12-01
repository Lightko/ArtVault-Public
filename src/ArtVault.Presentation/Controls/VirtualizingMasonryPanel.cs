namespace ArtVault.Presentation.Controls;

using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ArtVault.Presentation.Layout;
using ArtVault.Presentation.ViewModels;

/// <summary>Virtualizing shortest-column masonry panel with recycling.</summary>
public sealed class VirtualizingMasonryPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty RealizedContainerCountProperty =
        DependencyProperty.RegisterAttached(
            "RealizedContainerCount", typeof(int), typeof(VirtualizingMasonryPanel),
            new FrameworkPropertyMetadata(0));

    private Size _extent;
    private Size _viewport;
    private Vector _offset;
    private IReadOnlyList<MasonryItemRect> _rects = Array.Empty<MasonryItemRect>();
    private bool _canVerticallyScroll = true;

    public static int GetRealizedContainerCount(DependencyObject obj) =>
        (int)obj.GetValue(RealizedContainerCountProperty);

    public static void SetRealizedContainerCount(DependencyObject obj, int value) =>
        obj.SetValue(RealizedContainerCountProperty, value);

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? _viewport.Width : availableSize.Width;
        if (width <= 0) width = 800;
        RebuildLayout(width);

        var visible = MasonryLayoutEngine.VisibleIndices(_rects, _offset.Y,
            double.IsInfinity(availableSize.Height) ? _viewport.Height : availableSize.Height).ToList();

        var generator = (IItemContainerGenerator)ItemContainerGenerator;
        var realized = 0;

        // Clean children outside visible set
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            if (InternalChildren[i] is not UIElement ui) continue;
            var index = ((ItemContainerGenerator)ItemContainerGenerator).IndexFromContainer(ui);
            if (index < 0 || !visible.Contains(index))
            {
                if (ui is FrameworkElement { DataContext: ArtTileViewModel leaving })
                    leaving.CancelLoads();

                var pos = generator.GeneratorPositionFromIndex(index);
                if (index >= 0)
                {
                    generator.Remove(pos, 1);
                    RemoveInternalChildRange(i, 1);
                }
            }
        }

        foreach (var index in visible)
        {
            var pos = generator.GeneratorPositionFromIndex(index);
            using (generator.StartAt(pos, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
            {
                var child = generator.GenerateNext(out var isNew) as UIElement;
                if (child is null) continue;
                if (isNew)
                {
                    InsertInternalChild(InternalChildren.Count, child);
                    generator.PrepareItemContainer(child);
                }

                if (child is FrameworkElement { DataContext: ArtTileViewModel tile } &&
                    tile.Thumbnail is null)
                    _ = tile.LoadThumbnailAsync();

                var rect = _rects[index];
                child.Measure(new Size(rect.Width, rect.Height));
                realized++;
            }
        }

        _extent = new Size(width, MasonryLayoutEngine.TotalHeight(_rects));
        _viewport = new Size(width,
            double.IsInfinity(availableSize.Height) ? Math.Min(600, _extent.Height) : availableSize.Height);
        ScrollOwner?.InvalidateScrollInfo();

        var host = ItemsControl.GetItemsOwner(this) as DependencyObject ?? this;
        SetRealizedContainerCount(host, realized);
        return new Size(width, _viewport.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = (ItemContainerGenerator)ItemContainerGenerator;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (InternalChildren[i] is not UIElement child) continue;
            var index = generator.IndexFromContainer(child);
            if (index < 0 || index >= _rects.Count) continue;
            var r = _rects[index];
            child.Arrange(new Rect(r.X, r.Y - _offset.Y, r.Width, r.Height));
        }

        return finalSize;
    }

    private void RebuildLayout(double width)
    {
        var owner = ItemsControl.GetItemsOwner(this);
        var count = owner?.Items.Count ?? 0;
        var aspects = new double[count];
        for (var i = 0; i < count; i++)
        {
            aspects[i] = 1.4;
            if (owner!.Items[i] is ArtTileViewModel tile && tile.Aspect > 0)
                aspects[i] = tile.Aspect;
        }

        _rects = MasonryLayoutEngine.Pack(aspects, width);
    }

    public (long? AnchorId, double OffsetY) CaptureAnchor()
    {
        var owner = ItemsControl.GetItemsOwner(this);
        if (owner is null || _rects.Count == 0) return (null, 0);
        var pairs = new List<(long, MasonryItemRect)>();
        for (var i = 0; i < _rects.Count && i < owner.Items.Count; i++)
        {
            if (owner.Items[i] is ArtTileViewModel tile)
                pairs.Add((tile.Art.Id, _rects[i]));
        }

        return MasonryLayoutEngine.CaptureAnchor(pairs, _offset.Y);
    }

    public void RestoreAnchor(long? anchorId, double offsetY)
    {
        var owner = ItemsControl.GetItemsOwner(this);
        if (owner is null) return;
        RebuildLayout(_viewport.Width > 0 ? _viewport.Width : ActualWidth);
        var pairs = new List<(long, MasonryItemRect)>();
        for (var i = 0; i < _rects.Count && i < owner.Items.Count; i++)
        {
            if (owner.Items[i] is ArtTileViewModel tile)
                pairs.Add((tile.Art.Id, _rects[i]));
        }

        SetVerticalOffset(MasonryLayoutEngine.RestoreScrollY(pairs, anchorId, offsetY, _extent.Height, _viewport.Height));
    }

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get => _canVerticallyScroll; set => _canVerticallyScroll = value; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => _offset.X;
    public double VerticalOffset => _offset.Y;
    public ScrollViewer? ScrollOwner { get; set; }

    public void LineUp() => SetVerticalOffset(VerticalOffset - 48);
    public void LineDown() => SetVerticalOffset(VerticalOffset + 48);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageUp() => SetVerticalOffset(VerticalOffset - _viewport.Height);
    public void PageDown() => SetVerticalOffset(VerticalOffset + _viewport.Height);
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - 96);
    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + 96);
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        _offset.Y = Math.Max(0, Math.Min(offset, Math.Max(0, _extent.Height - _viewport.Height)));
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle;
}
